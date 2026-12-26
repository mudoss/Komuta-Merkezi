@echo off
setlocal EnableExtensions EnableDelayedExpansion
chcp 65001 >nul 2>&1
title Komuta Merkezi - Derleme
cd /d "%~dp0"
set "ROOT=%CD%"
set "APP_VERSION=1.0.0"
set "REL=%ROOT%\Release"
set "PORT=%REL%\Portable"
set "INST=%REL%\Installer"
set "WORK=%REL%\_work"
set "LOGDIR=%REL%\logs"
set "NOPAUSE=0"
if /i "%~1"=="/nopause" set "NOPAUSE=1"

if not exist "%LOGDIR%" mkdir "%LOGDIR%"
for /f %%T in ('powershell -NoProfile -Command "Get-Date -Format yyyyMMdd-HHmmss"') do set "TS=%%T"
set "LOG=%LOGDIR%\build-%TS%.log"
echo Komuta Merkezi derleme gunlugu %TS% > "%LOG%"

echo ==========================================================
echo   Komuta Merkezi %APP_VERSION% - Portable + Kurulum derlemesi
echo ==========================================================
echo Proje klasoru: "%ROOT%"
echo Gunluk       : "%LOG%"
echo.

if not exist "src\native\build-native.cmd" (
  echo [HATA] Kaynak dosyalar bulunamadi: "src" klasoru bu konumda yok.
  echo        ZIP icinden calistirmayin. Sag tik -^> "Tumunu ayikla" ile tamamen bir klasore cikarin.
  echo        Ornek: C:\GpuKontrol
  echo [HATA] src klasoru yok >> "%LOG%"
  goto :fail
)

rem ---------- 1) .NET SDK ----------
echo [1/8] .NET SDK denetleniyor...
call :find_dotnet
if not defined HAVE_DOTNET (
  echo       .NET SDK 8 veya uzeri bulunamadi.
  call :install winget "Microsoft.DotNet.SDK.8" ".NET 8 SDK (Microsoft, winget)" "https://dotnet.microsoft.com/download/dotnet/8.0"
  if errorlevel 1 goto :fail
  set "PATH=%ProgramFiles%\dotnet;!PATH!"
  call :find_dotnet
  if not defined HAVE_DOTNET ( echo [HATA] .NET SDK kurulumu dogrulanamadi. Yeni bir pencerede build.bat dosyasini tekrar calistirin. & goto :fail )
)
echo       Tamam.

rem ---------- 2) C++ derleyicisi ----------
echo [2/8] Visual C++ Build Tools denetleniyor...
call :find_vs
if not defined VCVARS (
  echo       Visual C++ derleme araclari bulunamadi. Native bilesenler icin gereklidir.
  call :install vs "" "Visual Studio 2022 Build Tools - C++ is yuku (Microsoft, yaklasik birkac GB)" "https://visualstudio.microsoft.com/downloads/ - Build Tools icin C++ is yukunu secin"
  if errorlevel 1 goto :fail
  call :find_vs
  if not defined VCVARS ( echo [HATA] Visual C++ araclari kurulduktan sonra bulunamadi. Bilgisayari yeniden baslatip build.bat dosyasini tekrar calistirin. & goto :fail )
)
echo       Tamam.

rem ---------- 3) Inno Setup ----------
echo [3/8] Inno Setup denetleniyor...
call :find_iscc
if not defined ISCC (
  echo       Inno Setup bulunamadi.
  call :install winget "JRSoftware.InnoSetup" "Inno Setup 6 (jrsoftware.org, winget)" "https://jrsoftware.org/isdl.php"
  if errorlevel 1 goto :fail
  call :find_iscc
  if not defined ISCC ( echo [HATA] Inno Setup derleyicisi ISCC.exe bulunamadi. & goto :fail )
)
echo       Tamam.

rem ---------- 4) Temizlik ----------
echo [4/8] Onceki ciktilar temizleniyor...
if exist "%PORT%" rd /s /q "%PORT%"
if exist "%INST%" rd /s /q "%INST%"
if exist "%WORK%" rd /s /q "%WORK%"
mkdir "%PORT%\Hook" "%INST%" "%WORK%\native" "%WORK%\publish" >nul 2>&1
if not exist "%PORT%\Hook" ( echo [HATA] Cikti klasorleri olusturulamadi. & goto :fail )

rem ---------- 5) Native bilesenler ----------
echo [5/8] Native bilesenler derleniyor (x64 + x86)...
call "src\native\build-native.cmd" "%VCVARS%" x64 "%WORK%\native" >> "%LOG%" 2>&1
if errorlevel 1 ( echo [HATA] x64 native derleme basarisiz. Ayrintilar: "%LOG%" & goto :fail )
call "src\native\build-native.cmd" "%VCVARS%" x86 "%WORK%\native" >> "%LOG%" 2>&1
if errorlevel 1 ( echo [HATA] x86 native derleme basarisiz. Ayrintilar: "%LOG%" & goto :fail )
echo       Tamam.

rem ---------- 6) .NET uygulamasi ----------
echo [6/8] Bagimliliklar geri yukleniyor ve uygulama derleniyor (Release)...
echo [ADIM 6] dotnet restore basliyor >> "%LOG%"
dotnet restore "src\app\GpuKontrol.csproj" >> "%LOG%" 2>&1
set "RC=!errorlevel!"
echo [ADIM 6] dotnet restore bitti, cikis kodu !RC! >> "%LOG%"
if not "!RC!"=="0" ( echo [HATA] dotnet restore basarisiz - internet baglantisi gerekir. & goto :fail )
echo [ADIM 6] dotnet publish basliyor >> "%LOG%"
dotnet publish "src\app\GpuKontrol.csproj" -c Release -nologo -p:Version=%APP_VERSION% -o "%WORK%\publish" >> "%LOG%" 2>&1
set "RC=!errorlevel!"
echo [ADIM 6] dotnet publish bitti, cikis kodu !RC! >> "%LOG%"
if not "!RC!"=="0" ( echo [HATA] dotnet publish basarisiz. & goto :fail )
if not exist "%WORK%\publish\KomutaMerkezi.exe" ( echo [HATA] publish tamamlandi ama KomutaMerkezi.exe olusmadi. & echo [ADIM 6] KomutaMerkezi.exe yok >> "%LOG%" & goto :fail )
echo       Tamam.

rem ---------- 7) Portable paketi ----------
echo [7/8] Portable surum hazirlaniyor...
robocopy "%WORK%\publish" "%PORT%" /E /XF *.pdb >> "%LOG%" 2>&1
if errorlevel 8 ( echo [HATA] Dosyalar kopyalanamadi. & goto :fail )
copy /y "%WORK%\native\GkGpu.dll" "%PORT%\" >> "%LOG%" 2>&1 || goto :fail
copy /y "%WORK%\native\GkWatchdog.exe" "%PORT%\" >> "%LOG%" 2>&1 || goto :fail
for %%F in (GkHook64.dll GkHook32.dll GkInjector64.exe GkInjector32.exe GkVulkan64.dll GkVulkan32.dll) do (
  copy /y "%WORK%\native\%%F" "%PORT%\Hook\" >> "%LOG%" 2>&1 || goto :fail
)
copy /y "src\native\vulkan\GpuKontrolVk64.json" "%PORT%\Hook\" >> "%LOG%" 2>&1 || goto :fail
copy /y "src\native\vulkan\GpuKontrolVk32.json" "%PORT%\Hook\" >> "%LOG%" 2>&1 || goto :fail
mkdir "%PORT%\Licenses" >nul 2>&1
copy /y "THIRD-PARTY-NOTICES.md" "%PORT%\Licenses\" >> "%LOG%" 2>&1
copy /y "src\native\third_party\ADLX\LICENSE" "%PORT%\Licenses\ADLX-LICENSE.txt" >> "%LOG%" 2>&1
copy /y "src\native\third_party\MinHook\LICENSE.txt" "%PORT%\Licenses\MinHook-LICENSE.txt" >> "%LOG%" 2>&1
copy /y "README.md" "%PORT%\README.md" >> "%LOG%" 2>&1
echo       Tamam.

rem ---------- Imzalama (kendinden imzali, yayinci: mudoss) ----------
echo       Program dosyalari imzalaniyor...
set "SIGN=powershell.exe -NoProfile -ExecutionPolicy Bypass -File"
for %%F in ("%PORT%\KomutaMerkezi.exe" "%PORT%\GkGpu.dll" "%PORT%\GkWatchdog.exe" "%PORT%\Hook\*.exe" "%PORT%\Hook\*.dll") do (
  %SIGN% "%ROOT%\installer\sign.ps1" "%%~fF" >> "%LOG%" 2>&1
  if errorlevel 1 ( echo [HATA] Imzalama basarisiz. Ayrintilar: "%LOG%" & goto :fail )
)

rem ---------- 8) Kurulum (Inno Setup) ----------
echo [8/8] Kurulum paketi (Inno Setup) olusturuluyor...
"%ISCC%" /Qp /DSign=1 "/Smudoss=%SIGN% $q%ROOT%\installer\sign.ps1$q $f" "/DAppVersion=%APP_VERSION%" "/DSourceDir=%PORT%" "/DOutDir=%INST%" "installer\GpuKontrol.iss" >> "%LOG%" 2>&1
if errorlevel 1 ( echo [HATA] Inno Setup derlemesi basarisiz. Ayrintilar: "%LOG%" & goto :fail )
echo       Tamam.

rem ---------- Dogrulama ----------
echo.
echo Ciktilar dogrulaniyor...
set "MISSING=0"
for %%F in ("%PORT%\KomutaMerkezi.exe" "%PORT%\GkGpu.dll" "%PORT%\GkWatchdog.exe" "%PORT%\Hook\GkHook64.dll" "%PORT%\Hook\GkHook32.dll" "%PORT%\Hook\GkInjector64.exe" "%PORT%\Hook\GkInjector32.exe" "%PORT%\Hook\GkVulkan64.dll" "%PORT%\Hook\GkVulkan32.dll") do (
  if not exist "%%~F" ( echo [EKSIK] %%~F & set "MISSING=1" ) else if %%~zF LSS 1024 ( echo [BOZUK] %%~F & set "MISSING=1" )
)
set "SETUP="
for %%F in ("%INST%\KomutaMerkezi-Setup-*.exe") do if %%~zF GTR 100000 set "SETUP=%%~F"
if not defined SETUP ( echo [EKSIK] Kurulum EXE'si olusmadi & set "MISSING=1" )
if "%MISSING%"=="1" ( echo [HATA] Cikti dogrulamasi basarisiz; paketleme basarili SAYILMAZ. & goto :fail )

if exist "%WORK%" rd /s /q "%WORK%"
echo.
echo ==========================================================
echo   DERLEME TAMAMLANDI (derleme ve paketleme dogrulandi)
echo ==========================================================
echo   Portable : "%PORT%\KomutaMerkezi.exe"
echo   Kurulum  : "!SETUP!"
echo   Gunluk   : "%LOG%"
echo.
echo   Not: Uygulama bu ortamda calistirilip denenmemistir; ilk
echo   calistirmayi ve donanim denemesini siz yapacaksiniz.
echo.
if not "%NOPAUSE%"=="0" exit /b 0
echo   "Bilinmeyen yayimci" uyarisi icin bu bilgisayarin mudoss sertifikasina
echo   guvenmesi gerekir. Yalnizca kendi bilgisayarinizda onaylayin.
choice /c EH /n /m "  Simdi guvenilsin mi? [E]vet / [H]ayir: "
if errorlevel 2 goto :done
%SIGN% "%ROOT%\installer\sign.ps1" -Trust
if errorlevel 1 ( echo   [UYARI] Sertifika eklenemedi. ) else ( echo   Sertifika eklendi. )
:done
pause
exit /b 0

:fail
echo.
echo ==========================================================
echo   DERLEME BASARISIZ
echo   Ayrintilar icin gunluk dosyasina bakin: "%LOG%"
echo ==========================================================
echo.
echo --- Gunlugun son satirlari (bu kismi kopyalayip gonderebilirsiniz) ---
powershell -NoProfile -Command "Get-Content -Tail 40 -LiteralPath $env:LOG"
echo --- son ---
if "%NOPAUSE%"=="0" pause
exit /b 1

rem ================= yardimci alt programlar =================
:find_dotnet
set "HAVE_DOTNET="
where dotnet >nul 2>&1 || exit /b 0
for /f "tokens=1 delims=." %%V in ('dotnet --list-sdks 2^>nul') do if %%V GEQ 8 set "HAVE_DOTNET=1"
exit /b 0

:find_vs
set "VCVARS="
set "PF86=%ProgramFiles(x86)%"
set "VSW=%PF86%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSW%" exit /b 0
set "VSPATH="
for /f "usebackq delims=" %%I in (`"%VSW%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSPATH=%%I"
if not defined VSPATH exit /b 0
if exist "%VSPATH%\VC\Auxiliary\Build\vcvarsall.bat" set "VCVARS=%VSPATH%\VC\Auxiliary\Build\vcvarsall.bat"
exit /b 0

:find_iscc
set "ISCC="
set "PF86=%ProgramFiles(x86)%"
for %%P in ("%PF86%\Inno Setup 6\ISCC.exe" "%ProgramFiles%\Inno Setup 6\ISCC.exe" "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe") do if exist "%%~P" set "ISCC=%%~P"
if not defined ISCC for /f "delims=" %%I in ('where ISCC.exe 2^>nul') do set "ISCC=%%I"
exit /b 0

rem :install <winget|vs> <paket-id> <aciklama> <elle-indirme-adresi>
:install
echo.
echo       Eksik arac: %~3
echo       Resmi kurulum yontemi (winget) kullanilabilir; bu islem yonetici izni (UAC) isteyebilir.
choice /c EH /n /m "      Simdi kurulsun mu? [E]vet / [H]ayir: "
if errorlevel 2 (
  echo       Elle kurulum adresi: %~4
  echo       Kurduktan sonra build.bat dosyasini tekrar calistirin.
  exit /b 1
)
where winget >nul 2>&1
if errorlevel 1 (
  echo [HATA] winget bulunamadi. Elle kurun: %~4
  exit /b 1
)
echo       Kuruluyor, lutfen bekleyin...
if /i "%~1"=="vs" (
  winget install -e --id Microsoft.VisualStudio.2022.BuildTools --accept-package-agreements --accept-source-agreements --override "--wait --quiet --norestart --add Microsoft.VisualStudio.Workload.VCTools --includeRecommended" >> "%LOG%" 2>&1
) else (
  winget install -e --id %~2 --accept-package-agreements --accept-source-agreements >> "%LOG%" 2>&1
)
if errorlevel 1 (
  echo [HATA] Kurulum basarisiz veya iptal edildi. Elle kurun: %~4
  exit /b 1
)
exit /b 0
