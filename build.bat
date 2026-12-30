@echo off
rem Builds the fork. Needs the .NET SDK (dotnet) and SolidWorks installed. Close SolidWorks first.
dotnet build "%~dp0SW2URDF\SW2URDF.csproj" -c Release
pause
