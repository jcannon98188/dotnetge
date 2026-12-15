@echo off
rem The one repo build command (ADR 0029). Usage: build.cmd [check|build|test|ci] [--configuration Release]
dotnet run --project "%~dp0eng\Build\DotNetGE.Build.csproj" -- %*
exit /b %ERRORLEVEL%
