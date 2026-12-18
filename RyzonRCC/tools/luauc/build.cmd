@echo off
                                                                                                         
                                                                                                                             
setlocal
if defined RYZON_LLVM_MINGW_ROOT (
  powershell -NoProfile -File "%~dp0..\build-native.ps1" -Target Compiler
  exit /b
)
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
for /f "usebackq delims=" %%v in (`call "%VSWHERE%" -latest -prerelease -products * -property installationPath`) do set "VS=%%v"
if not defined VS (echo Visual Studio with C++ tools not found & exit /b 1)
call "%VS%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
set "L=%~dp0..\..\reference\luau-0.742"
if not exist "%L%\Compiler\include\Luau\Compiler.h" (echo Fetch the pinned Luau source with tools\fetch-luau.ps1 first & exit /b 1)
set "S=%~dp0signer"
if not exist "%~dp0obj" mkdir "%~dp0obj"
cl /nologo /O2 /EHsc /std:c++20 /MT /DNDEBUG ^
  /DBLAKE3_NO_SSE2 /DBLAKE3_NO_SSE41 /DBLAKE3_NO_AVX2 /DBLAKE3_NO_AVX512 ^
  /I"%L%\Common\include" /I"%L%\Ast\include" /I"%L%\Bytecode\include" /I"%L%\Compiler\include" ^
  /I"%S%" /I"%S%\include" /I"%S%\vendor\blake3" ^
  /Fo"%~dp0obj\\" /Fe"%~dp0ryzon-luauc.exe" ^
  "%~dp0ryzon-luauc.cpp" ^
  "%L%\Common\src\*.cpp" "%L%\Ast\src\*.cpp" "%L%\Bytecode\src\*.cpp" "%L%\Compiler\src\*.cpp" ^
  "%S%\src\bits.cpp" "%S%\src\solver.cpp" "%S%\src\signer.cpp" ^
  "%S%\vendor\blake3\blake3.c" "%S%\vendor\blake3\blake3_dispatch.c" "%S%\vendor\blake3\blake3_portable.c" || exit /b 1
echo built %~dp0ryzon-luauc.exe
