; SPDX-License-Identifier: GPL-2.0-only
; Copyright (C) 2026 UroborosCompany
;
; Установщик. Собирает его scripts/Build-Release.ps1:
;   ISCC /DVersion=0.1.0 /DFileVersion=0.1.0 /DSource=папка /DOutput=папка installer\UMC.iss

#ifndef Source
  #error Запускайте через scripts/Build-Release.ps1
#endif
#define Name "UrosMovieCore"

[Setup]
; Не менять: по этому номеру новая версия находит прежнюю.
AppId={{B0E5B7C1-6E5D-4C0B-9B56-7A1D5C2F43E8}
AppName={#Name}
AppVersion={#Version}
AppVerName={#Name} {#Version}
AppPublisher=UroborosCompany
AppPublisherURL=https://github.com/UroborosCompany/UMC
AppCopyright=Copyright (C) 2026 UroborosCompany
VersionInfoVersion={#FileVersion}
UninstallDisplayIcon={app}\UMC.exe
UninstallDisplayName={#Name}

ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 версии 1607: с неё работает .NET 10.
MinVersion=10.0.14393

; По умолчанию ставим только себе, без пароля администратора.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
DefaultDirName={autopf}\{#Name}
DisableProgramGroupPage=yes
DisableReadyPage=yes

WizardStyle=modern dynamic
SetupIconFile=..\src\UMC.App\Assets\umc.ico
WizardSmallImageFile=..\src\UMC.App\Assets\logo.png
OutputDir={#Output}
OutputBaseFilename={#Name}-{#Version}-setup
Compression=lzma2/max
SolidCompression=yes
LZMAUseSeparateProcess=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[CustomMessages]
en.RemoveSettings=Remove your UrosMovieCore settings and presets too?
ru.RemoveSettings=Удалить и ваши настройки и пресеты UrosMovieCore?

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[InstallDelete]
; У новой версии FFmpeg другие имена библиотек: прежние остались бы лежать.
Type: filesandordirs; Name: "{app}\ffmpeg"
Type: filesandordirs; Name: "{app}\dict"
Type: filesandordirs; Name: "{app}\licenses"

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\{#Name}"; Filename: "{app}\UMC.exe"
Name: "{autodesktop}\{#Name}"; Filename: "{app}\UMC.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\UMC.exe"; Description: "{cm:LaunchProgram,{#Name}}"; Flags: nowait postinstall skipifsilent
; Программа обновляет сама себя: после установки её надо открыть снова.
Filename: "{app}\UMC.exe"; Parameters: "--updated"; Flags: nowait runasoriginaluser; Check: IsUpdate

[Code]
const
  SYNCHRONIZE = $100000;

function OpenProcess(Access: DWORD; Inherit: BOOL; Id: DWORD): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function WaitForSingleObject(Handle: THandle; Milliseconds: DWORD): DWORD;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): BOOL;
  external 'CloseHandle@kernel32.dll stdcall';

function IsUpdate: Boolean;
begin
  Result := ExpandConstant('{param:UPDATE|0}') = '1';
end;

// Программа запускает установщик и закрывается. Её файлы можно заменить, только когда она закроется совсем.
function InitializeSetup: Boolean;
var
  Handle: THandle;
begin
  Result := True;
  Handle := OpenProcess(SYNCHRONIZE, False, StrToIntDef(ExpandConstant('{param:WAITPID|0}'), 0));
  if Handle <> 0 then
  begin
    WaitForSingleObject(Handle, 60000);
    CloseHandle(Handle);
  end;
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Settings: String;
begin
  // При установке для всех здесь оказалась бы папка администратора, а не того, кто работал в программе.
  if (Step = usPostUninstall) and not IsAdminInstallMode then
  begin
    Settings := ExpandConstant('{userappdata}\{#Name}');
    if DirExists(Settings) and
      (SuppressibleMsgBox(CustomMessage('RemoveSettings'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES) then
      DelTree(Settings, True, True, True);
  end;
end;
