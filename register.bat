@echo off
rem Registers the SW2URDF Pro fork with SolidWorks. Run as administrator. Close SolidWorks first.
set DLL=%~dp0SW2URDF\bin\Release\net48\SW2URDF_Pro.dll
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\RegAsm.exe" /codebase "%DLL%"
if errorlevel 1 (echo RegAsm FAILED - are you running as administrator? & pause & exit /b 1)
echo Registered %DLL%
pause
