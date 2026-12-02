@echo off
rem Builds Deventry in Release and starts it (README, "Getting started"). Run it from anywhere, or double-click it. A
rem build that's up to date takes a few seconds: only what's changed since the last one is built again.
rem run-macos.sh and run-linux.sh do the same on macOS and Linux.
rem
rem Anything after the script's name goes to Deventry:
rem   run-windows.bat --folder D:\Projects\Game     opens a tab in that folder
rem
rem It builds with the .NET SDK that global.json names, with the first dotnet that has it: the one in DOTNET_ROOT, the
rem one on PATH, then the one in %USERPROFILE%\.dotnet. Deventry runs on that dotnet's .NET.
rem
rem The build is a source build: it runs from a copy of itself, so you can build again while it runs, and offers to
rem restart into each new build (DESIGN.md, "Working on Deventry"). If Deventry is already running, the launch goes
rem to that one, as starting it a second time does.
setlocal
set "PROJECT=%~dp0src\Deventry.App\Deventry.App.csproj"

rem dotnet reads global.json from the folder it runs in, so it runs in the checkout. Deventry starts in the folder
rem this was run from, so a relative --folder means what it did there.
pushd "%~dp0" || exit /b 1
if not defined DEVENTRY_HOME if not defined CLAUDETTE_HOME if exist ".git" call :profile || goto :failed
set "DOTNET="
set "FOUND="
if defined DOTNET_ROOT call :try "%DOTNET_ROOT%\dotnet.exe"
for /f "delims=" %%d in ('where dotnet 2^>nul') do call :try "%%d"
call :try "%USERPROFILE%\.dotnet\dotnet.exe"
if not defined DOTNET goto :nosdk

"%DOTNET%" build "%PROJECT%" -c Release -nologo || goto :failed
rem What dotnet run would start: the build's Deventry.exe.
set "APP="
for /f "delims=" %%p in ('""%DOTNET%" msbuild "%PROJECT%" -nologo -getProperty:RunCommand -p:Configuration=Release"') do set "APP=%%p"
if not exist "%APP%" (
    echo The build succeeded, but Deventry.exe isn't where it said: "%APP%"
    goto :failed
)
popd

rem Deventry.exe looks for .NET in DOTNET_ROOT before the one installed for every user, so it finds this one even
rem when it's only in %USERPROFILE%\.dotnet.
for %%d in ("%DOTNET%") do set "DOTNET_ROOT=%%~dpd"
set "DOTNET_ROOT=%DOTNET_ROOT:~0,-1%"
start "" "%APP%" %*
exit /b 0

:profile
git rev-parse --verify HEAD >nul || exit /b 1
for /f "delims=" %%b in ('git rev-parse --symbolic-full-name HEAD') do (
    if "%%b"=="refs/heads/main" exit /b 0
    if "%%b"=="refs/heads/dev" exit /b 0
)
rem Hash the checkout and ref, without expanding a branch name as batch syntax.
for /f "delims=" %%h in ('git rev-parse --show-toplevel --symbolic-full-name HEAD ^| git hash-object --stdin') do set "DEVENTRY_HOME=%LOCALAPPDATA%\Deventry-Branches\%%h"
if not defined DEVENTRY_HOME exit /b 1
echo Development profile: "%DEVENTRY_HOME%"
exit /b 0

:try
rem Takes the dotnet named if it has the SDK and none before it did. FOUND keeps the first that's there, to say what
rem it has if none do.
if defined DOTNET exit /b 0
if not exist "%~1" exit /b 0
if not defined FOUND set "FOUND=%~1"
"%~1" --version >nul 2>nul && set "DOTNET=%~1"
exit /b 0

:nosdk
set "WANTED=the .NET SDK that global.json names"
for /f "delims=" %%v in ('powershell -NoProfile -Command "(Get-Content global.json -Raw | ConvertFrom-Json).sdk.version" 2^>nul') do set "WANTED=the .NET SDK %%v, which global.json names"
if defined FOUND (
    echo Deventry builds with %WANTED%, and "%FOUND%" doesn't have it. It has:
    "%FOUND%" --list-sdks
) else (
    echo Deventry builds with %WANTED%, and dotnet isn't installed.
)
echo Install that SDK from https://dotnet.microsoft.com/download/dotnet, then run this again.
goto :failed

:failed
popd
rem Double-clicked, the window would close before the error could be read. Explorer runs a batch file with cmd /c, as
rem PowerShell does, so both pause; a cmd prompt doesn't. The /c comes out before the comparison, whose = would split it.
setlocal EnableDelayedExpansion
set "LAUNCH=!CMDCMDLINE!"
set "OTHERWISE=!LAUNCH:/c =!"
if /i not "!OTHERWISE!"=="!LAUNCH!" pause
exit /b 1
