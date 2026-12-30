; Installer for SW2URDF Pro. Build it with build_installer.bat (needs Inno Setup 6).
; Developed and modified by Kaushika Dinushan. Based on SW2URDF 1.6.1 and its installer by Stephen Brawner. MIT license.
;
; The add-in is registered with plain registry entries (the same ones RegAsm writes for the add-in class).
; "ISCC /DTestInstall Install.iss" makes a copy that installs for the current user only, without administrator
; rights. It is for testing the installer on a PC where the add-in is already listed in SolidWorks.

#define AppName    "SW2URDF Pro"
#define DllName    "SW2URDF_Pro.dll"
#define BinDir     "..\SW2URDF\bin\Release\net48"
#define DllVersion GetVersionNumbersString(AddBackslash(SourcePath) + BinDir + "\" + DllName)
#define AppVersion Copy(DllVersion, 1, RPos(".", DllVersion) - 1)
#define AddInGuid  "{{3d1f0a52-8c4e-4b7a-a6d2-5e9b0c7f1a24}"
#define ClassName  "SW2URDF.SW.SwAddin"
#define AsmName    "SW2URDF_Pro, Version=" + DllVersion + ", Culture=neutral, PublicKeyToken=null"
#define InprocKey  "Software\Classes\CLSID\" + AddInGuid + "\InprocServer32"
#ifdef TestInstall
  #define ClsRoot  "HKCU64"
#else
  #define ClsRoot  "HKLM64"
#endif

[Setup]
#ifdef TestInstall
AppId=SW2URDF_Pro_Test
PrivilegesRequired=lowest
OutputBaseFilename=SW2URDF_Pro_TestSetup
#else
AppId={{9F2B6C14-7D35-4E0A-8B61-C3A9D05E7F42}
PrivilegesRequired=admin
OutputBaseFilename=SW2URDF_Pro_Setup_{#AppVersion}
#endif
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Kaushika Dinushan
AppCopyright=Copyright (c) 2015-2020 Stephen Brawner, Copyright (c) 2026 Kaushika Dinushan
AppComments=Developed and modified by Kaushika Dinushan. Based on SW2URDF 1.6.1 by Stephen Brawner.
VersionInfoVersion={#DllVersion}
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
DisableWelcomePage=no
LicenseFile=..\LICENSE
OutputDir=OUTPUT
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
; The start-up tick in SolidWorks is stored per user
UsedUserAreasWarning=no
UninstallDisplayName={#AppName} {#AppVersion}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
WelcomeLabel2=This installs [name/ver], a SolidWorks add-in that exports assemblies to URDF.%n%nDeveloped and modified by Kaushika Dinushan.%nBased on SW2URDF 1.6.1 by Stephen Brawner.%n%nClose SolidWorks before you continue.
FinishedLabel=[name] is installed.%n%nStart SolidWorks, open an assembly and choose Tools > Export as URDF (Pro).%n%nIf the menu item is missing: Tools > Add-Ins, tick "SW2URDF Pro" on both sides.
FinishedLabelNoIcons=[name] is installed.%n%nStart SolidWorks, open an assembly and choose Tools > Export as URDF (Pro).%n%nIf the menu item is missing: Tools > Add-Ins, tick "SW2URDF Pro" on both sides.

[Files]
Source: "{#BinDir}\{#DllName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#BinDir}\log4net.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#BinDir}\CsvHelper.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#BinDir}\MathNet.Numerics.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#BinDir}\images\*.png"; DestDir: "{app}\images"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "..\THIRD_PARTY_NOTICES.md"; DestDir: "{app}"; DestName: "THIRD_PARTY_NOTICES.txt"; Flags: ignoreversion
Source: "..\licenses\*.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; DestName: "README.txt"; Flags: ignoreversion

[Registry]
; Old entries first: Windows would load the highest version it finds, which could be a deleted build
Root: {#ClsRoot}; Subkey: "Software\Classes\CLSID\{#AddInGuid}"; ValueType: none; Flags: deletekey
Root: {#ClsRoot}; Subkey: "Software\Classes\CLSID\{#AddInGuid}"; ValueType: string; ValueData: "{#ClassName}"; Flags: uninsdeletekey
Root: {#ClsRoot}; Subkey: "Software\Classes\CLSID\{#AddInGuid}\Implemented Categories\{{62C8FE65-4EBB-45e7-B440-6E39B2CDBF29}"; ValueType: none
Root: {#ClsRoot}; Subkey: "{#InprocKey}"; ValueType: string; ValueData: "mscoree.dll"
Root: {#ClsRoot}; Subkey: "{#InprocKey}"; ValueType: string; ValueName: "ThreadingModel"; ValueData: "Both"
Root: {#ClsRoot}; Subkey: "{#InprocKey}"; ValueType: string; ValueName: "Class"; ValueData: "{#ClassName}"
Root: {#ClsRoot}; Subkey: "{#InprocKey}"; ValueType: string; ValueName: "Assembly"; ValueData: "{#AsmName}"
Root: {#ClsRoot}; Subkey: "{#InprocKey}"; ValueType: string; ValueName: "RuntimeVersion"; ValueData: "v4.0.30319"
Root: {#ClsRoot}; Subkey: "{#InprocKey}"; ValueType: string; ValueName: "CodeBase"; ValueData: "{code:DllUrl}"
Root: {#ClsRoot}; Subkey: "{#InprocKey}\{#DllVersion}"; ValueType: string; ValueName: "Class"; ValueData: "{#ClassName}"
Root: {#ClsRoot}; Subkey: "{#InprocKey}\{#DllVersion}"; ValueType: string; ValueName: "Assembly"; ValueData: "{#AsmName}"
Root: {#ClsRoot}; Subkey: "{#InprocKey}\{#DllVersion}"; ValueType: string; ValueName: "RuntimeVersion"; ValueData: "v4.0.30319"
Root: {#ClsRoot}; Subkey: "{#InprocKey}\{#DllVersion}"; ValueType: string; ValueName: "CodeBase"; ValueData: "{code:DllUrl}"
#ifndef TestInstall
; List of add-ins in SolidWorks, and "start with SolidWorks" for this user
Root: HKLM64; Subkey: "Software\SolidWorks\AddIns\{#AddInGuid}"; ValueType: dword; ValueData: "0"; Flags: uninsdeletekey
Root: HKLM64; Subkey: "Software\SolidWorks\AddIns\{#AddInGuid}"; ValueType: string; ValueName: "Title"; ValueData: "{#AppName}"
Root: HKLM64; Subkey: "Software\SolidWorks\AddIns\{#AddInGuid}"; ValueType: string; ValueName: "Description"; ValueData: "SolidWorks to URDF exporter. Developed and modified by Kaushika Dinushan. Based on SW2URDF 1.6.1 by Stephen Brawner."
Root: HKCU64; Subkey: "Software\SolidWorks\AddInsStartup\{#AddInGuid}"; ValueType: dword; ValueData: "1"; Flags: uninsdeletekey
#endif

[Code]
function DllUrl(Param: String): String;
begin
  Result := ExpandConstant('{app}\{#DllName}');
  StringChangeEx(Result, '\', '/', True);
  Result := 'file:///' + Result;
end;

function SolidWorksRuns: Boolean;
var
  Locator, Wmi, List: Variant;
begin
  Result := False;
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Wmi := Locator.ConnectServer('.', 'root\cimv2');
    List := Wmi.ExecQuery('SELECT ProcessId FROM Win32_Process WHERE Name="SLDWORKS.exe"');
    Result := List.Count > 0;
  except
    Log('Could not check for a running SolidWorks: ' + GetExceptionMessage);
  end;
end;

function WaitForSolidWorksToClose: Boolean;
begin
  Result := True;
  while Result and SolidWorksRuns do
    Result := SuppressibleMsgBox('SolidWorks is running. Save your work, close SolidWorks, then press Retry.',
      mbError, MB_RETRYCANCEL, IDCANCEL) = IDRETRY;
end;

function SolidWorks2025OrNewer: Boolean;
var
  Year: Integer;
begin
  Result := False;
  for Year := 2025 to 2040 do
    if RegKeyExists(HKLM64, 'SOFTWARE\SolidWorks\SOLIDWORKS ' + IntToStr(Year)) then Result := True;
end;

function InitializeSetup: Boolean;
begin
  Result := False;
  if not IsDotNetInstalled(net48, 0) then
  begin
    SuppressibleMsgBox('.NET Framework 4.8 is missing. Install it from Microsoft first, then run this setup again.', mbError, MB_OK, IDOK);
    Exit;
  end;
  if not SolidWorks2025OrNewer then
    if SuppressibleMsgBox('SolidWorks 2025 or newer was not found on this PC. The add-in is only tested with SolidWorks 2025.'#13#10#13#10'Install anyway?',
      mbConfirmation, MB_YESNO, IDYES) <> IDYES then Exit;
  Result := WaitForSolidWorksToClose;
end;

function InitializeUninstall: Boolean;
begin
  Result := WaitForSolidWorksToClose;
end;
