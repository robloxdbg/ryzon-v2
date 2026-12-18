@echo off
                                                                                                                  
                                                                           
setlocal
if defined RYZON_LLVM_MINGW_ROOT (
  powershell -NoProfile -File "%~dp0..\build-native.ps1" -Target Vm
  exit /b
)
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
for /f "usebackq delims=" %%v in (`call "%VSWHERE%" -latest -prerelease -products * -property installationPath`) do set "VS=%%v"
if not defined VS (echo Visual Studio with C++ tools not found & exit /b 1)
call "%VS%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
set "L=%~dp0..\..\reference\luau-0.742"
if not exist "%L%\VM\include\lua.h" (echo Fetch the pinned Luau source with tools\fetch-luau.ps1 first & exit /b 1)
if not exist "%~dp0obj" mkdir "%~dp0obj"
cl /nologo /O2 /EHsc /std:c++20 /MT /DNDEBUG /LD ^
  "/DLUA_API=extern \"C\" __declspec(dllexport)" "/DLUACODE_API=extern \"C\" __declspec(dllexport)" ^
  /I"%L%\Common\include" /I"%L%\Ast\include" /I"%L%\Bytecode\include" /I"%L%\Compiler\include" /I"%L%\VM\include" /I"%L%\VM\src" ^
  /Fo"%~dp0obj\\" /Fe"%~dp0ryzon-luau.dll" ^
  "%~dp0ryzon-luau.cpp" ^
  "%L%\Common\src\*.cpp" "%L%\Ast\src\*.cpp" "%L%\Bytecode\src\*.cpp" "%L%\Compiler\src\*.cpp" "%L%\VM\src\*.cpp" || exit /b 1
echo built %~dp0ryzon-luau.dll
