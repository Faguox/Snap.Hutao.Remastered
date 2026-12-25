; Snap.Hutao.Remastered — isolated toolbox test installer

#define MyAppName "Genshin Mini Toolbox (Test)"
#define MyAppShortName "Genshin Mini Toolbox Test"
#ifndef MyAppVersion
  #define MyAppVersion "1.19.4.0"
#endif
#define MyAppPublisher "Faguox"
#define MyAppURL "https://github.com/Faguox/Snap.Hutao.Remastered"
#define MyAppExeName "Snap.Hutao.Remastered.exe"
#define MyAppAssocName "Genshin Mini Toolbox Test Protocol"
#define MyAppAssocKey "hutao-toolbox-test"
#define CodeSigningCertificateFileName "SnapHutaoRemasteringProjectCodeSigning.cer"

#define PublishDir "Publish"
#define OutputDir "..\\publish"

[Setup]
AppId={{7D0B8C91-5A3E-4B8F-9C62-8F3D4A1E72B6}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={autopf}\\Genshin Mini Toolbox Test
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
LicenseFile=..\\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename=Genshin-Mini-Toolbox-Test-{#MyAppVersion}-Setup
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesInstallIn64BitMode=x64compatible
ChangesAssociations=yes
DisableProgramGroupPage=no
SetupIconFile=..\\src\\Snap.Hutao.Remastered\\Snap.Hutao.Remastered\\Assets\\Logo.ico
UninstallDisplayIcon={app}\\{#MyAppExeName}
UninstallDisplayName={#MyAppName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"

[CustomMessages]
CreateStartMenuIcon=Create a Start Menu shortcut(&S)
chinesesimplified.CreateStartMenuIcon=创建开始菜单快捷方式(&S)

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: checkedonce
Name: "startmenuicon"; Description: "{cm:CreateStartMenuIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: checkedonce

[Files]
Source: "{#PublishDir}\\*"; DestDir: "{app}"; Excludes: "BundledImages\\*"; Flags: ignoreversion recursesubdirs createallsubdirs
#ifdef IncludeBundledImages
Source: "{#PublishDir}\\BundledImages\\*"; DestDir: "{app}\\BundledImages"; Flags: ignoreversion recursesubdirs createallsubdirs
#endif
#ifdef CodeSigningCertificatePath
Source: "{#CodeSigningCertificatePath}"; DestDir: "{tmp}"; DestName: "{#CodeSigningCertificateFileName}"; Flags: ignoreversion deleteafterinstall
#endif

#ifdef IncludeBundledImages
[InstallDelete]
Type: filesandordirs; Name: "{app}\\BundledImages"
#endif

[Registry]
; Register a test-only protocol and AppUserModelId; do not claim the original hutao:// protocol.
Root: HKLM; Subkey: "Software\\Classes\\{#MyAppAssocKey}"; ValueType: string; ValueName: ""; ValueData: "URL:{#MyAppAssocName}"; Flags: uninsdeletekey
Root: HKLM; Subkey: "Software\\Classes\\{#MyAppAssocKey}"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""; Flags: uninsdeletekey
Root: HKLM; Subkey: "Software\\Classes\\{#MyAppAssocKey}\\shell\\open\\command"; ValueType: string; ValueName: ""; ValueData: """{app}\\{#MyAppExeName}"" ""----AppNotificationActivated:"" ""%1""""; Flags: uninsdeletekey
Root: HKLM; Subkey: "Software\\Classes\\AppUserModelId\\Faguox.GenshinMiniToolbox.Test"; ValueType: string; ValueName: "DisplayName"; ValueData: "{#MyAppName}"; Flags: uninsdeletekey
Root: HKLM; Subkey: "Software\\Classes\\AppUserModelId\\Faguox.GenshinMiniToolbox.Test"; ValueType: string; ValueName: "IconUri"; ValueData: "{app}\\{#MyAppExeName}"; Flags: uninsdeletekey

[Icons]
Name: "{group}\\{#MyAppShortName}"; Filename: "{app}\\{#MyAppExeName}"; Tasks: startmenuicon
Name: "{group}\\{cm:UninstallProgram,{#MyAppShortName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\\{#MyAppShortName}"; Filename: "{app}\\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppShortName}}"; Flags: nowait postinstall skipifsilent

[Code]
const
#ifdef CodeSigningCertificatePath
  CodeSigningCertificateThumbprint = '{#CodeSigningCertificateThumbprint}';
#endif
  CodeSigningCertificateFileName = '{#CodeSigningCertificateFileName}';
  CertificateTrustMarkerKey = 'Software\\Faguox\\GenshinMiniToolboxTest';
  CertificateTrustMarkerValue = 'InstallerCreatedTrustedPeopleThumbprint';

#ifdef CodeSigningCertificatePath
function CertificateExistsInTrustedPeople: Boolean;
begin
  Result := RegKeyExists(HKEY_LOCAL_MACHINE,
    'SOFTWARE\\Microsoft\\SystemCertificates\\TrustedPeople\\Certificates\\' + CodeSigningCertificateThumbprint);
end;

procedure InstallCodeSigningCertificate;
var
  CertPath: string;
  ResultCode: Integer;
begin
  ResultCode := -1;
  CertPath := ExpandConstant('{tmp}\\' + CodeSigningCertificateFileName);
  if not FileExists(CertPath) then Exit;
  if CertificateExistsInTrustedPeople then Exit;

  if Exec('certutil.exe', '-addstore TrustedPeople "' + CertPath + '"', '', SW_HIDE,
    ewWaitUntilTerminated, ResultCode) and (ResultCode = 0) and CertificateExistsInTrustedPeople then
  begin
    RegWriteStringValue(HKEY_LOCAL_MACHINE, CertificateTrustMarkerKey,
      CertificateTrustMarkerValue, CodeSigningCertificateThumbprint);
  end;
end;

procedure RemoveInstallerOwnedCodeSigningCertificate;
var
  InstalledThumbprint: string;
  ResultCode: Integer;
begin
  ResultCode := -1;
  if not RegQueryStringValue(HKEY_LOCAL_MACHINE, CertificateTrustMarkerKey,
    CertificateTrustMarkerValue, InstalledThumbprint) then Exit;
  if CompareText(InstalledThumbprint, CodeSigningCertificateThumbprint) <> 0 then Exit;
  if not CertificateExistsInTrustedPeople then
  begin
    RegDeleteValue(HKEY_LOCAL_MACHINE, CertificateTrustMarkerKey, CertificateTrustMarkerValue);
    Exit;
  end;

  if Exec('certutil.exe', '-delstore TrustedPeople ' + CodeSigningCertificateThumbprint, '',
    SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0) and not CertificateExistsInTrustedPeople then
  begin
    RegDeleteValue(HKEY_LOCAL_MACHINE, CertificateTrustMarkerKey, CertificateTrustMarkerValue);
  end;
end;
#endif

procedure CurStepChanged(CurStep: TSetupStep);
begin
#ifdef CodeSigningCertificatePath
  if CurStep = ssPostInstall then InstallCodeSigningCertificate;
#endif
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: string;
begin
#ifdef CodeSigningCertificatePath
  if CurUninstallStep = usUninstall then RemoveInstallerOwnedCodeSigningCertificate;
#endif
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent then
  begin
    if MsgBox('是否同时删除测试版用户数据和缓存？' + #13#10 +
      'Do you also want to remove test-build user data and cache?',
      mbConfirmation, MB_YESNO) = IDYES then
    begin
      DataDir := ExpandConstant('{localappdata}\\SnapHutaoRemastered.ToolboxTest');
      if DirExists(DataDir) then DelTree(DataDir, True, True, True);
    end;
  end;
end;
