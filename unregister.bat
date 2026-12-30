@echo off
rem Unregisters the SW2URDF Pro fork. Run as administrator. Close SolidWorks first.
set DLL=%~dp0SW2URDF\bin\Release\net48\SW2URDF_Pro.dll
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\RegAsm.exe" /unregister "%DLL%"
pause
