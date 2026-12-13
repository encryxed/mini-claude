@echo off
rem Builds dist\MiniClaude.exe (framework-dependent single file; needs the .NET 10 Desktop + ASP.NET Core runtimes).
cd /d "%~dp0"
if not exist miniclaude.ico python make_icon.py || goto :err
if exist dist\MiniClaude.exe del /q dist\MiniClaude.exe
dotnet publish MiniClaude.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
rem dotnet can exit non-zero from an unrelated workload-logger crash after a good publish, so judge by the output file.
if not exist dist\MiniClaude.exe goto :err
echo.
echo Built dist\MiniClaude.exe
exit /b 0
:err
echo Build failed.
exit /b 1
