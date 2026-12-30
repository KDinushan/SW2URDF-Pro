@echo off
rem Builds the add-in and then the installer: INSTALL\OUTPUT\SW2URDF_Pro_Setup_<version>.exe
rem Needs the .NET SDK, SolidWorks and Inno Setup 6 (https://jrsoftware.org/isinfo.php). Close SolidWorks first.
setlocal
set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not exist "%ISCC%" set "ISCC=%ProgramFiles%\Inno Setup 6\ISCC.exe"
if not exist "%ISCC%" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if not exist "%ISCC%" (echo Inno Setup 6 was not found. & exit /b 1)
dotnet build "%~dp0SW2URDF\SW2URDF.csproj" -c Release -v q || exit /b 1
"%ISCC%" /Q "%~dp0INSTALL\Install.iss" || exit /b 1
dir /b "%~dp0INSTALL\OUTPUT\*.exe"
