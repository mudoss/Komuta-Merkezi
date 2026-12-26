@echo off
rem Dahili betik: build.bat tarafindan cagrilir. Kullanim: build-native.cmd "<vcvarsall.bat>" <x64|x86> "<cikis klasoru>"
setlocal EnableExtensions
set "ARCH=%~2"
set "OUT=%~3"
call "%~1" %ARCH% >nul 2>&1
if errorlevel 1 ( echo [HATA] vcvarsall %ARCH% calistirilamadi & exit /b 1 )
set "N=%~dp0"
if "%N:~-1%"=="\" set "N=%N:~0,-1%"
set "TP=%N%\third_party"
set "ADLX=%TP%\ADLX\SDK"
set "SFX=64"
if /i "%ARCH%"=="x86" set "SFX=32"
set "OBJ=%OUT%\obj%SFX%"
set "CXX=/nologo /std:c++17 /O2 /MT /EHsc /W1 /DNDEBUG"

echo --- [%ARCH%] MinHook
mkdir "%OBJ%\minhook" 2>nul
cl /nologo /c /O2 /MT /I"%TP%\MinHook\include" /Fo"%OBJ%\minhook\\" "%TP%\MinHook\src\buffer.c" "%TP%\MinHook\src\hook.c" "%TP%\MinHook\src\trampoline.c" "%TP%\MinHook\src\hde\hde32.c" "%TP%\MinHook\src\hde\hde64.c"
if errorlevel 1 exit /b 1
set MH="%OBJ%\minhook\buffer.obj" "%OBJ%\minhook\hook.obj" "%OBJ%\minhook\trampoline.obj" "%OBJ%\minhook\hde32.obj" "%OBJ%\minhook\hde64.obj"

echo --- [%ARCH%] GkHook%SFX%.dll (DirectX 9/10/11/12 + OpenGL)
mkdir "%OBJ%\hook" 2>nul
cl %CXX% /LD /I"%TP%\MinHook\include" /Fo"%OBJ%\hook\\" "%N%\hook\dllmain.cpp" %MH% /Fe"%OUT%\GkHook%SFX%.dll" /link /NOLOGO d3d9.lib d3d10.lib d3d11.lib d3d12.lib dxgi.lib d3dcompiler.lib dxguid.lib opengl32.lib gdi32.lib user32.lib
if errorlevel 1 exit /b 1

echo --- [%ARCH%] GkInjector%SFX%.exe
mkdir "%OBJ%\injector" 2>nul
cl %CXX% /Fo"%OBJ%\injector\\" "%N%\injector\main.cpp" /Fe"%OUT%\GkInjector%SFX%.exe" /link /NOLOGO user32.lib
if errorlevel 1 exit /b 1

echo --- [%ARCH%] GkVulkan%SFX%.dll (Vulkan katmani)
mkdir "%OBJ%\vk" 2>nul
cl %CXX% /LD /I"%TP%\VulkanHeaders" /Fo"%OBJ%\vk\\" "%N%\hook\vk_layer.cpp" /Fe"%OUT%\GkVulkan%SFX%.dll" /link /NOLOGO user32.lib /DEF:"%N%\vulkan\GkVulkan.def"
if errorlevel 1 exit /b 1

if /i not "%ARCH%"=="x64" exit /b 0
echo --- [x64] GkGpu.dll (AMD ADLX + NVIDIA NVML)
mkdir "%OBJ%\gpu" 2>nul
set AI=/I"%ADLX%\Include" /I"%ADLX%\ADLXHelper\Windows\Cpp" /I"%ADLX%\Platform\Windows" /I"%N%\gpu"
cl %CXX% /LD %AI% /Fo"%OBJ%\gpu\\" "%N%\gpu\gkgpu.cpp" "%ADLX%\ADLXHelper\Windows\Cpp\ADLXHelper.cpp" "%ADLX%\Platform\Windows\WinAPIs.cpp" /Fe"%OUT%\GkGpu.dll" /link /NOLOGO user32.lib
if errorlevel 1 exit /b 1

echo --- [x64] GkWatchdog.exe (kurtarma bekcisi)
mkdir "%OBJ%\wd" 2>nul
cl %CXX% %AI% /Fo"%OBJ%\wd\\" "%N%\watchdog\main.cpp" "%N%\gpu\gkgpu.cpp" "%ADLX%\ADLXHelper\Windows\Cpp\ADLXHelper.cpp" "%ADLX%\Platform\Windows\WinAPIs.cpp" /Fe"%OUT%\GkWatchdog.exe" /link /NOLOGO shell32.lib user32.lib
if errorlevel 1 exit /b 1
exit /b 0
