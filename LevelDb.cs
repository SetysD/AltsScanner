using System;
using System.IO;
using System.Text;

namespace AltScan
{
    // Maly czytnik LevelDB (pliki .log i .ldb/.sst), uzywany przez Chromium/Electron (Discord) w "Local Storage" i "Session Storage".
    // Pliki .ldb sa kompresowane Snappy - zwykle szukanie tekstu w surowych bajtach ich nie widzi, dlatego trzeba je rozpakowac.
    static class LevelDb
    {
        const ulong TableMagic = 0xdb4775248b80fb57UL;

        // Czyta jeden plik. Zwraca false, gdy to nie wyglada na poprawny plik LevelDB. cb dostaje (klucz, wartosc) dla kazdego wpisu "put".
        public static bool ReadFile(string path, byte[] data, Action<byte[], byte[]> cb)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            try
            {
                if (ext == ".log") { ReadLog(data, cb); return true; }
                return ReadTable(data, cb);
            }
            catch (Exception) { return false; }
        }

        // ---- varint ----
        static ulong Varint64(byte[] d, ref int p)
        {
            ulong r = 0; int shift = 0;
            while (true)
            {
                if (p >= d.Length || shift > 63) throw new InvalidDataException();
                byte b = d[p++];
                r |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) return r;
                shift += 7;
            }
        }

        static int Varint32(byte[] d, ref int p)
        {
            ulong v = Varint64(d, ref p);
            if (v > int.MaxValue) throw new InvalidDataException();
            return (int)v;
        }

        // ---- .log ----
        static void ReadLog(byte[] d, Action<byte[], byte[]> cb)
        {
            const int BlockSize = 32768;
            MemoryStream rec = null;
            int pos = 0;
            while (pos + 7 <= d.Length)
            {
                int remain = BlockSize - (pos % BlockSize);
                if (remain < 7) { pos += remain; continue; }
                int len = d[pos + 4] | (d[pos + 5] << 8);
                int type = d[pos + 6];
                int start = pos + 7;
                if (type == 0 && len == 0) { pos += remain; continue; }
                if (type < 1 || type > 4 || len > remain - 7 || start + len > d.Length)
                {
                    rec = null; pos += remain; continue;
                }
                if (type == 1)
                {
                    byte[] b = new byte[len]; Buffer.BlockCopy(d, start, b, 0, len);
                    ReadBatch(b, cb); rec = null;
                }
                else if (type == 2)
                {
                    rec = new MemoryStream(); rec.Write(d, start, len);
                }
                else if (type == 3)
                {
                    if (rec != null) rec.Write(d, start, len);
                }
                else
                {
                    if (rec != null)
                    {
                        rec.Write(d, start, len);
                        ReadBatch(rec.ToArray(), cb);
                        rec = null;
                    }
                }
                pos = start + len;
            }
        }

        static void ReadBatch(byte[] b, Action<byte[], byte[]> cb)
        {
            try
            {
                if (b.Length < 12) return;
                int p = 12;
                while (p < b.Length)
                {
                    byte tag = b[p++];
                    if (tag == 1)
                    {
                        int kl = Varint32(b, ref p);
                        if (p + kl > b.Length) return;
                        byte[] k = new byte[kl]; Buffer.BlockCopy(b, p, k, 0, kl); p += kl;
                        int vl = Varint32(b, ref p);
                        if (p + vl > b.Length) return;
                        byte[] v = new byte[vl]; Buffer.BlockCopy(b, p, v, 0, vl); p += vl;
                        cb(k, v);
                    }
                    else if (tag == 0)
                    {
                        int kl = Varint32(b, ref p);
                        p += kl;
                    }
                    else return;
                }
            }
            catch (Exception) { }
        }

        // ---- .ldb / .sst ----
        static bool ReadTable(byte[] d, Action<byte[], byte[]> cb)
        {
            if (d.Length < 48) return false;
            if (BitConverter.ToUInt64(d, d.Length - 8) != TableMagic) return false;
            int p = d.Length - 48;
            Varint64(d, ref p); Varint64(d, ref p); // metaindex (nieuzywany)
            ulong idxOff = Varint64(d, ref p), idxSize = Varint64(d, ref p);
            byte[] index = ReadBlock(d, idxOff, idxSize);
            if (index == null) return false;
            Entries(index, delegate (byte[] ik, byte[] handle)
            {
                try
                {
                    int q = 0;
                    ulong bo = Varint64(handle, ref q), bs = Varint64(handle, ref q);
                    byte[] blk = ReadBlock(d, bo, bs);
                    if (blk == null) return;
                    Entries(blk, delegate (byte[] key, byte[] val)
                    {
                        if (key.Length < 8) return;
                        if (key[key.Length - 8] == 0) return; // znacznik usuniecia
                        byte[] uk = new byte[key.Length - 8];
                        Buffer.BlockCopy(key, 0, uk, 0, uk.Length);
                        cb(uk, val);
                    });
                }
                catch (Exception) { }
            });
            return true;
        }

        static byte[] ReadBlock(byte[] d, ulong off, ulong size)
        {
            if (off > (ulong)d.Length || size > (ulong)d.Length || off + size + 5 > (ulong)d.Length) return null;
            int o = (int)off, s = (int)size;
            byte type = d[o + s];
            if (type == 0)
            {
                byte[] r = new byte[s]; Buffer.BlockCopy(d, o, r, 0, s); return r;
            }
            if (type == 1) return Snappy(d, o, s);
            return null;
        }

        static void Entries(byte[] blk, Action<byte[], byte[]> cb)
        {
            int n = blk.Length;
            if (n < 4) return;
            int nr = BitConverter.ToInt32(blk, n - 4);
            if (nr < 0 || nr > (n - 4) / 4) return;
            int limit = n - 4 - 4 * nr;
            int p = 0;
            byte[] prev = new byte[0];
            try
            {
                while (p < limit)
                {
                    int shared = Varint32(blk, ref p), non = Varint32(blk, ref p), vl = Varint32(blk, ref p);
                    if (shared > prev.Length || (long)p + non + vl > limit) break;
                    byte[] key = new byte[shared + non];
                    Buffer.BlockCopy(prev, 0, key, 0, shared);
                    Buffer.BlockCopy(blk, p, key, shared, non); p += non;
                    byte[] val = new byte[vl];
                    Buffer.BlockCopy(blk, p, val, 0, vl); p += vl;
                    prev = key;
                    cb(key, val);
                }
            }
            catch (Exception) { }
        }

        // ---- Snappy ----
        static byte[] Snappy(byte[] src, int off, int len)
        {
            try
            {
                int p = off, end = off + len;
                ulong ul = 0; int shift = 0;
                while (true)
                {
                    byte b = src[p++];
                    ul |= (ulong)(b & 0x7F) << shift;
                    if ((b & 0x80) == 0) break;
                    shift += 7;
                    if (shift > 35) return null;
                }
                if (ul > 128UL * 1024 * 1024) return null;
                byte[] dst = new byte[(int)ul];
                int d = 0;
                while (p < end)
                {
                    int tag = src[p++];
                    int type = tag & 3;
                    if (type == 0)
                    {
                        int l = tag >> 2;
                        if (l >= 60)
                        {
                            int nb = l - 59; l = 0;
                            for (int i = 0; i < nb; i++) l |= src[p++] << (8 * i);
                        }
                        l += 1;
                        if (l < 0 || p + l > end || d + l > dst.Length) return null;
                        Buffer.BlockCopy(src, p, dst, d, l); p += l; d += l;
                    }
                    else
                    {
                        int l, o;
                        if (type == 1) { l = ((tag >> 2) & 7) + 4; o = ((tag >> 5) << 8) | src[p++]; }
                        else if (type == 2) { l = (tag >> 2) + 1; o = src[p] | (src[p + 1] << 8); p += 2; }
                        else { l = (tag >> 2) + 1; o = src[p] | (src[p + 1] << 8) | (src[p + 2] << 16) | (src[p + 3] << 24); p += 4; }
                        if (o <= 0 || o > d || d + l > dst.Length) return null;
                        for (int i = 0; i < l; i++) { dst[d] = dst[d - o]; d++; }
                    }
                }
                return d == dst.Length ? dst : null;
            }
            catch (Exception) { return null; }
        }

        // ---- dekodowanie tekstu z Chromium ----
        // Wartosc Local Storage: 1. bajt 0 = UTF-16LE, 1 = Latin-1. Session Storage: UTF-16LE bez bajtu formatu.
        public static string DecodeValue(byte[] v)
        {
            if (v == null || v.Length == 0) return "";
            if (v[0] == 1) return Encoding.GetEncoding(28591).GetString(v, 1, v.Length - 1);
            if (v[0] == 0 && v.Length >= 3) return Encoding.Unicode.GetString(v, 1, (v.Length - 1) & ~1);
            if (v.Length >= 2 && v[1] == 0) return Encoding.Unicode.GetString(v, 0, v.Length & ~1);
            return Encoding.UTF8.GetString(v);
        }

        // Klucz: bajty zerowe usuwamy (UTF-16), znaki sterujace zamieniamy na spacje.
        public static string DecodeKey(byte[] k)
        {
            StringBuilder sb = new StringBuilder(k.Length);
            foreach (byte b in k)
            {
                if (b == 0) continue;
                sb.Append(b < 32 ? ' ' : (char)b);
            }
            return sb.ToString();
        }
    }
}
