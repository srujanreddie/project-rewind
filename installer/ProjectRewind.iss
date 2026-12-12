; ProjectRewind Inno Setup Script Template (Windows 10/11 x64)
; Build first with:
;   dotnet publish src/ProjectRewind.App/ProjectRewind.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o publish/win-x64

#define MyAppName "Project Rewind"
#define MyAppVersion "6.0.0"
#define MyAppPublisher "Project Rewind"
#define MyAppExeName "ProjectRewind.App.exe"
#define MyHostName "com.projectrewind.host"

[Setup]
AppId={{8F9B3C21-6E1A-4D7E-A9F5-2B74D61E0200}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\Project Rewind
DefaultGroupName={#MyAppName}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=..\dist
OutputBaseFilename=ProjectRewind-Setup-x64-{#MyAppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
AppMutex=Local\ProjectRewind.SingleInstance
SetupIconFile=..\src\ProjectRewind.App\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "startup"; Description: "Launch Project Rewind automatically on Windows startup"; GroupDescription: "Background Recall"

[Files]
Source: "..\publish\win-x64\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\ProjectRewind.Extension\*"; DestDir: "{app}\ProjectRewind.Extension"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
; Optional Launch on Windows Startup
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "ProjectRewind"; ValueData: """{app}\{#MyAppExeName}"""; Tasks: startup; Flags: uninsdeletevalue

; Native Messaging Host registration for Chromium browsers
Root: HKCU; Subkey: "Software\Google\Chrome\NativeMessagingHosts\{#MyHostName}"; ValueType: string; ValueData: "{localappdata}\ProjectRewind\{#MyHostName}.json"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Microsoft\Edge\NativeMessagingHosts\{#MyHostName}"; ValueType: string; ValueData: "{localappdata}\ProjectRewind\{#MyHostName}.json"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\{#MyHostName}"; ValueType: string; ValueData: "{localappdata}\ProjectRewind\{#MyHostName}.json"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Vivaldi\NativeMessagingHosts\{#MyHostName}"; ValueType: string; ValueData: "{localappdata}\ProjectRewind\{#MyHostName}.json"; Flags: uninsdeletekey

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[Code]
procedure CurStepChanged(CurStep: TSetupStep);
var
  ManifestDir, ManifestPath, ExePathEscaped, JsonBody: String;
begin
  if CurStep = ssPostInstall then
  begin
    ManifestDir := ExpandConstant('{localappdata}\ProjectRewind');
    ForceDirectories(ManifestDir);
    ManifestPath := ManifestDir + '\{#MyHostName}.json';
    ExePathEscaped := ExpandConstant('{app}\{#MyAppExeName}');
    StringChangeEx(ExePathEscaped, '\', '\\', True);

    JsonBody :=
      '{' + #13#10 +
      '  "name": "{#MyHostName}",' + #13#10 +
      '  "description": "Project Rewind Browser Bridge",' + #13#10 +
      '  "path": "' + ExePathEscaped + '",' + #13#10 +
      '  "type": "stdio",' + #13#10 +
      '  "allowed_origins": [' + #13#10 +
      '    "chrome-extension://lcnmejplmiofjkkkahilelfplfdofbom/"' + #13#10 +
      '  ]' + #13#10 +
      '}';
    SaveStringToFile(ManifestPath, JsonBody, False);
  end;
end;
