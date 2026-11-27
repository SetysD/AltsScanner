@echo off
where dotnet >nul 2>nul
if errorlevel 1 (
  echo Nie znaleziono .NET SDK. Zainstaluj .NET SDK 8 lub nowszy: https://dotnet.microsoft.com/download
  pause
  exit /b 1
)
dotnet build -c Release
if errorlevel 1 (
  echo.
  echo Kompilacja nie powiodla sie. Skopiuj komunikaty o bledach powyzej.
  pause
  exit /b 1
)
echo.
echo Plik: bin\Release\net48\AltScan.exe
for %%A in (bin\Release\net48\AltScan.exe) do echo Rozmiar: %%~zA bajtow ^(limit 10 MB = 10485760^)
pause
