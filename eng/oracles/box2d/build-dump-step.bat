@echo off
rem Builds Box2D v3.1.1 as a static Release library and the step harness dump_step.c against it. One-off local build; see README.md.
rem
rem   build-dump-step.bat <box2d-source-dir> <build-dir> [sse2|avx2|scalar]
rem
rem   <box2d-source-dir>  a checkout of https://github.com/erincatto/box2d at tag v3.1.1 (commit 8c661469c9507d3ad6fbd2fea3f1aa71669c2fe3)
rem   <build-dir>         receives lib\ (the CMake build) and dump_step.exe
rem   sse2 (default)      Box2D's default build: 4-wide SSE2 contact solver
rem   avx2                -DBOX2D_AVX2=ON: 8-wide AVX2 contact solver (MSVC /arch:AVX2)
rem   scalar              -DBOX2D_DISABLE_SIMD=ON: scalar fallback (the C code path with no intrinsics)
rem
rem Environment: VCVARS names vcvars64.bat; when unset the newest Visual Studio with the C++ tools is found with vswhere. cmake must be on PATH.
setlocal
if "%~2"=="" (
  echo usage: %~nx0 ^<box2d-source-dir^> ^<build-dir^> [sse2^|avx2^|scalar]
  exit /b 2
)
set "SRC=%~f1"
set "OUT=%~f2"
set "VARIANT=%~3"
if "%VARIANT%"=="" set "VARIANT=sse2"
set "SIMD="
if /i "%VARIANT%"=="avx2" set "SIMD=-DBOX2D_AVX2=ON"
if /i "%VARIANT%"=="scalar" set "SIMD=-DBOX2D_DISABLE_SIMD=ON"
if "%VCVARS%"=="" (
  for /f "usebackq delims=" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -find VC\Auxiliary\Build\vcvars64.bat`) do set "VCVARS=%%i"
)
if "%VCVARS%"=="" (
  echo vcvars64.bat not found: set VCVARS
  exit /b 1
)
call "%VCVARS%" || exit /b 1
if not exist "%OUT%" mkdir "%OUT%"
cmake -S "%SRC%" -B "%OUT%\lib" -G "NMake Makefiles" -DCMAKE_BUILD_TYPE=Release -DBOX2D_SAMPLES=OFF -DBOX2D_UNIT_TESTS=OFF -DBOX2D_BENCHMARKS=OFF -DBOX2D_DOCS=OFF -DBOX2D_VALIDATE=OFF -DBUILD_SHARED_LIBS=OFF %SIMD% || exit /b 1
cmake --build "%OUT%\lib" || exit /b 1
cl /nologo /O2 /MD /W3 /D_CRT_SECURE_NO_WARNINGS /I"%SRC%\include" /Fo"%OUT%\\" /Fe"%OUT%\dump_step.exe" "%~dp0dump_step.c" "%OUT%\lib\src\box2d.lib" || exit /b 1
echo built %OUT%\dump_step.exe (%VARIANT%)
exit /b 0
