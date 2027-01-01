; LunaSetup.exe: one window, no administrator rights, no downloads. Built by tools/Publish.ps1.
; Needs Version (x.y.z) and Source (the published folder). Preview builds the window only and installs nothing, Dpi draws it at another scale.
#ifndef Version
  #error Pass /DVersion=x.y.z
#endif
; Older versions do not know the window background.
#if Ver < EncodeVer(6, 7, 3)
  #error Inno Setup 6.7.3 or later is needed
#endif

[Setup]
; Never change AppId: an update finds the installed copy by it.
AppId=Luna.MoonAudio.41f6b4
AppName=Luna
AppVersion={#Version}
AppVerName=Luna {#Version}
AppPublisher=capitalisming
AppPublisherURL=https://github.com/capitalisming/Luna
AppSupportURL=https://github.com/capitalisming/Luna/issues
AppCopyright=Copyright (c) 2026 capitalisming
VersionInfoVersion={#Version}
DefaultDirName={localappdata}\Programs\Luna
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
OutputBaseFilename=LunaSetup
SetupIconFile=..\src\Luna.App\Presentation\MoonSound.ico
UninstallDisplayIcon={app}\Luna.exe
UninstallDisplayName=Luna
Compression=lzma2/max
SolidCompression=yes
; The window has one page of its own, see [Code].
DisableWelcomePage=yes
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=no
ShowLanguageDialog=no
LanguageDetectionMethod=uilanguage
UsePreviousLanguage=no
UsePreviousAppDir=no
; Windows asks a running Luna to end. Luna finishes a write to the headset first.
CloseApplications=yes
RestartApplications=no
WizardStyle=modern light windows11 hidebevels
WizardBackColor=#fafafa
WizardBackImageFile=art\back-100.png,art\back-150.png,art\back-200.png,art\back-250.png
WizardKeepAspectRatio=no
#ifdef Preview
CreateAppDir=no
Uninstallable=no
#endif

[Languages]
; The first one is used when Windows has another language.
Name: en; MessagesFile: compiler:Default.isl
Name: ru; MessagesFile: compiler:Languages\Russian.isl
Name: zh; MessagesFile: ChineseSimplified.isl

[CustomMessages]
en.Install=Install
en.InstallLuna=Install Luna
en.Update=Update
en.UpdateLuna=Update Luna
en.For=For MOONDROP GM01 Pro
en.Shortcut=Desktop shortcut
en.Installing=Installing Luna
en.Done=Luna is ready
en.DoneHelp=Plug in the receiver and turn on the headset
en.Launch=Open Luna
en.Close=Close
en.CloseLuna=Luna is open
en.CloseLunaHelp=Setup will close it and continue. Your settings stay.
en.Restart=Restart Windows first
en.RestartHelp=An earlier installation has to finish. Restart the PC and open this file again.
en.Continue=Continue
en.OtherCopy=Another copy of Luna is running from a different folder.%n%nRight-click its icon near the clock, choose Exit, then press Try again.
en.StillOpen=Luna is open.%n%nRight-click its icon near the clock, choose Exit, then press Try again.
ru.Install=Установить
ru.InstallLuna=Установить Luna
ru.Update=Обновить
ru.UpdateLuna=Обновить Luna
ru.For=Для MOONDROP GM01 Pro
ru.Shortcut=Ярлык на рабочем столе
ru.Installing=Устанавливаем Luna
ru.Done=Luna готова
ru.DoneHelp=Вставьте донгл и включите наушники
ru.Launch=Открыть Luna
ru.Close=Закрыть
ru.CloseLuna=Luna сейчас открыта
ru.CloseLunaHelp=Установщик закроет её и продолжит. Настройки сохранятся.
ru.Restart=Перезагрузите Windows
ru.RestartHelp=Прошлая установка ещё не закончена. Перезагрузите компьютер и снова откройте этот файл.
ru.Continue=Продолжить
ru.OtherCopy=Запущена другая копия Luna, из другой папки.%n%nНажмите правой кнопкой на её значок у часов, выберите «Выход», затем нажмите «Попробовать снова».
ru.StillOpen=Luna сейчас открыта.%n%nНажмите правой кнопкой на её значок у часов, выберите «Выход», затем нажмите «Попробовать снова».
zh.Install=安装
zh.InstallLuna=安装 Luna
zh.Update=更新
zh.UpdateLuna=更新 Luna
zh.For=适用于 MOONDROP GM01 Pro
zh.Shortcut=创建桌面快捷方式
zh.Installing=正在安装 Luna
zh.Done=Luna 已就绪
zh.DoneHelp=请插入 USB 接收器并打开耳机
zh.Launch=打开 Luna
zh.Close=关闭
zh.CloseLuna=Luna 正在运行
zh.CloseLunaHelp=安装程序将关闭 Luna 并继续，您的设置会保留。
zh.Restart=请先重启 Windows
zh.RestartHelp=上一次安装尚未完成。请重启电脑，然后再次打开此文件。
zh.Continue=继续
zh.OtherCopy=另一个文件夹中的 Luna 正在运行。%n%n请右键单击时钟旁的 Luna 图标并选择“退出”，然后点击“重试”。
zh.StillOpen=Luna 正在运行。%n%n请右键单击时钟旁的 Luna 图标并选择“退出”，然后点击“重试”。

[Tasks]
Name: desktopicon; Description: {cm:Shortcut}; Flags: unchecked

[Files]
Source: art\*.bmp; Flags: dontcopy
#ifndef Preview
Source: {#Source}\*; DestDir: {app}; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
; Files of an older version must not mix with the new ones. Settings are in another folder.
Type: files; Name: {app}\*.dll; Check: HasLuna
Type: files; Name: {app}\*.json; Check: HasLuna

[Icons]
Name: {userprograms}\Luna; Filename: {app}\Luna.exe
Name: {userdesktop}\Luna; Filename: {app}\Luna.exe; Tasks: desktopicon
#endif

[Code]
const
  Left0 = 372;
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\Luna.MoonAudio.41f6b4_is1';
  Ink = $1B1816;
  Muted = $67605B;
  Paper = $FAFAFA;
  // The name that Luna holds while it runs, see Program.cs.
  Running = 'Local\Luna.MoonAudio.41f6b4';
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  ApprovedKey = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run';

var
  Title, Note: TNewStaticText;
  Shortcut: TNewCheckBox;
  Action, Leave: TBitmapButton;
  Track, Bar: TPanel;
  Updating, Placed, Contrast: Boolean;

function GetDpiForSystem: Cardinal;
  external 'GetDpiForSystem@user32.dll stdcall';

// ScaleX and ScaleY follow the font and differ from each other, which would distort the picture.
function Px(Value: Integer): Integer;
begin
#ifdef Dpi
  Result := (Value * {#Dpi} + 48) / 96;
#else
  Result := (Value * Integer(GetDpiForSystem) + 48) / 96;
#endif
end;

function HasLuna: Boolean;
begin
  Result := FileExists(ExpandConstant('{app}\Luna.exe'));
end;

function CopyIsRunning(const Exe: String): Boolean;
var
  Stream: TFileStream;
begin
  // Windows does not let anyone write to the file of a running program.
  Result := False;
  if FileExists(Exe) then
    try
      Stream := TFileStream.Create(Exe, fmOpenReadWrite or fmShareDenyNone);
      Stream.Free;
    except
      Result := True;
    end;
end;

function Text(const Font: String; Size, Y: Integer; Color: TColor): TNewStaticText;
begin
  Result := TNewStaticText.Create(WizardForm);
  Result.Parent := WizardForm;
  Result.AutoSize := False;
  Result.WordWrap := True;
  Result.ShowAccelChar := False;
  Result.Font.Name := Font;
  Result.Font.Height := -Px(Size);
  // Inno draws no background picture in a contrast theme, so the text follows that theme.
  if Contrast then Result.Font.Color := clWindowText else Result.Font.Color := Color;
  // Keeps the colour of the text. The rest of the style makes the label transparent.
  Result.StyleElements := [seClient, seBorder];
  Result.SetBounds(Px(Left0), Px(Y), Px(360), Px(Size * 3 / 2));
end;

function Face(const Latin: String): String;
begin
  if ActiveLanguage = 'zh' then Result := 'Microsoft YaHei UI' else Result := Latin;
end;

// Draws the caption on the picture of an empty button, so that the button looks the same in every theme.
procedure Paint(Button: TBitmapButton; const Caption: String; Color: TColor);
var
  Image: TBitmap;
  Scale: Integer;
  Name: String;
begin
  Scale := (Px(100) + 12) / 25 * 25;
  if Scale < 100 then Scale := 100;
  if Scale = 225 then Scale := 200;
  if Scale > 250 then Scale := 250;
  if Button = Leave then Name := 'leave-' else Name := 'button-';
  Name := Name + IntToStr(Scale) + '.bmp';
  ExtractTemporaryFile(Name);
  Image := TBitmap.Create;
  try
    Image.LoadFromFile(ExpandConstant('{tmp}\') + Name);
    Image.Canvas.Font.Name := Face('Segoe UI');
    Image.Canvas.Font.Height := -Px(16);
    if Button = Leave then Image.Canvas.Font.Height := -Px(13);
    Image.Canvas.Font.Color := Color;
    Image.Canvas.Brush.Style := bsClear;
    Image.Canvas.TextOut((Image.Width - Image.Canvas.TextWidth(Caption)) / 2,
      (Image.Height - Image.Canvas.TextHeight(Caption)) / 2, Caption);
    Button.Bitmap := Image;
    Button.Caption := Caption;
  finally
    Image.Free;
  end;
end;

procedure ButtonClick(Sender: TObject);
begin
  WizardForm.ActiveControl := TBitmapButton(Sender);
  WizardForm.NextButton.OnClick(WizardForm.NextButton);
end;

function MakeButton(Y, Height: Integer): TBitmapButton;
begin
  Result := TBitmapButton.Create(WizardForm);
  Result.Parent := WizardForm;
  // The control keeps a margin of 2 pixels for its focus frame.
  Result.SetBounds(Px(Left0) - 2, Px(Y) - 2, Px(274) + 4, Px(Height) + 4);
  Result.Cursor := crHand;
  Result.OnClick := @ButtonClick;
end;

procedure InitializeWizard;
var
  Flags, Tasks: String;
begin
  Contrast := RegQueryStringValue(HKCU, 'Control Panel\Accessibility\HighContrast', 'Flags', Flags)
    and (StrToIntDef(Flags, 0) mod 2 = 1);
  Updating := RegKeyExists(HKCU, UninstallKey);
  WizardForm.Caption := 'Luna';
  WizardForm.Left := WizardForm.Left + (WizardForm.ClientWidth - Px(760)) / 2;
  WizardForm.Top := WizardForm.Top + (WizardForm.ClientHeight - Px(350)) / 2;
  WizardForm.ClientWidth := Px(760);
  WizardForm.ClientHeight := Px(350);
  // The standard pages keep working, out of sight. Setup gives the focus to its own buttons and greys out
  // the close box without Cancel, so they stay visible outside the window.
  WizardForm.OuterNotebook.Visible := False;
  WizardForm.NextButton.Left := -Px(2000);
  WizardForm.NextButton.TabStop := False;
  WizardForm.BackButton.Left := -Px(2000);
  WizardForm.BackButton.TabStop := False;
  WizardForm.CancelButton.Left := -Px(2000);
  WizardForm.CancelButton.TabStop := False;
  WizardForm.BeveledLabel.Left := -Px(2000);

  Title := Text(Face('Segoe UI Light'), 28, 120, Ink);
  Note := Text(Face('Segoe UI'), 13, 164, Muted);
  Note.Height := Px(38);

  Shortcut := TNewCheckBox.Create(WizardForm);
  Shortcut.Parent := WizardForm;
  Shortcut.Caption := ' ' + CustomMessage('Shortcut');
  Shortcut.Font.Name := Face('Segoe UI');
  Shortcut.Font.Height := -Px(13);
  Shortcut.SetBounds(Px(Left0 + 2), Px(204), Px(300), Px(24));
  // Only a shortcut that Setup made itself, the owner may have another one with this name.
  Placed := RegQueryStringValue(HKCU, UninstallKey, 'Inno Setup: Selected Tasks', Tasks) and (Pos('desktopicon', Tasks) > 0)
    and FileExists(ExpandConstant('{userdesktop}\Luna.lnk'));
  Shortcut.Checked := Placed or WizardIsTaskSelected('desktopicon');

  Action := MakeButton(246, 44);
  Leave := MakeButton(298, 32);
  Paint(Leave, CustomMessage('Close'), Muted);

  Track := TPanel.Create(WizardForm);
  Track.Parent := WizardForm;
  Track.BevelOuter := bvNone;
  Track.ParentBackground := False;
  Track.StyleElements := [];
  Track.Color := $DCDCDC;
  Track.SetBounds(Px(Left0), Px(216), Px(274), Px(2));
  Bar := TPanel.Create(WizardForm);
  Bar.Parent := Track;
  Bar.BevelOuter := bvNone;
  Bar.ParentBackground := False;
  Bar.StyleElements := [];
  Bar.Color := $2C37C9;
  Bar.SetBounds(0, 0, 0, Track.Height);
end;

procedure CurInstallProgressChanged(CurProgress, MaxProgress: Integer);
begin
  if MaxProgress > 0 then
  begin
    Bar.Width := Round(Track.Width * (CurProgress * 1.0 / MaxProgress));
    Note.Caption := IntToStr(Round(100.0 * CurProgress / MaxProgress)) + ' %';
  end;
end;

// The shortcut is chosen on the first page.
function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := PageID = wpSelectTasks;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  // An update keeps the shortcut that is already there.
  Shortcut.Visible := (CurPageID = wpReady) and not Placed;
  Track.Visible := CurPageID = wpInstalling;
  Action.Visible := CurPageID <> wpInstalling;
  Leave.Visible := CurPageID = wpFinished;
  case CurPageID of
    wpReady:
      begin
        if Updating then Title.Caption := CustomMessage('UpdateLuna') else Title.Caption := CustomMessage('InstallLuna');
        Note.Caption := CustomMessage('For');
        if Updating then Paint(Action, CustomMessage('Update'), clWhite) else Paint(Action, CustomMessage('Install'), clWhite);
      end;
    wpPreparing:
      if WizardForm.PreparingMemo.Visible then
      begin
        Title.Caption := CustomMessage('CloseLuna');
        Note.Caption := CustomMessage('CloseLunaHelp');
        Paint(Action, CustomMessage('Continue'), clWhite);
      end
      else if WizardForm.PreparingLabel.Visible then
      begin
        // Files of an earlier installation wait for a restart. Setup would restart Windows on its own here.
        WizardForm.PreparingNoRadio.Checked := True;
        Title.Caption := CustomMessage('Restart');
        Note.Caption := CustomMessage('RestartHelp');
        Paint(Action, CustomMessage('Close'), clWhite);
      end
      else
      begin
        // Setup is still looking for programs that use the files.
        Action.Visible := False;
        Title.Caption := CustomMessage('Installing');
        Note.Caption := '';
      end;
    wpInstalling:
      begin
        Title.Caption := CustomMessage('Installing');
        Note.Caption := '';
      end;
    wpFinished:
      begin
        Title.Caption := CustomMessage('Done');
        Note.Caption := CustomMessage('DoneHelp');
        Paint(Action, CustomMessage('Launch'), clWhite);
      end;
  end;
  if Action.Visible and not WizardSilent then WizardForm.ActiveControl := Action;
end;

// Also runs for Enter and for a silent installation, where False ends Setup.
function NextButtonClick(CurPageID: Integer): Boolean;
var
  Code: Integer;
begin
  Result := True;
  if (CurPageID = wpReady) and not WizardSilent then
  begin
    if Shortcut.Checked then WizardSelectTasks('desktopicon') else WizardSelectTasks('!desktopicon');
  end;
#ifndef Preview
  // A copy from another folder would answer instead of the new one.
  if CurPageID = wpReady then
    while Result and CheckForMutexes(Running) and not CopyIsRunning(ExpandConstant('{app}\Luna.exe')) do
      Result := SuppressibleMsgBox(CustomMessage('OtherCopy'), mbError, MB_RETRYCANCEL, IDCANCEL) = IDRETRY;
  if (CurPageID = wpFinished) and not WizardSilent and (WizardForm.ActiveControl <> Leave) then
    Exec(ExpandConstant('{app}\Luna.exe'), '', ExpandConstant('{app}'), SW_SHOWNORMAL, ewNoWait, Code);
#endif
end;

function InitializeUninstall: Boolean;
begin
  Result := True;
  while Result and CopyIsRunning(ExpandConstant('{app}\Luna.exe')) do
    Result := SuppressibleMsgBox(CustomMessage('StillOpen'), mbError, MB_RETRYCANCEL, IDCANCEL) = IDRETRY;
end;

// Luna writes its own "Start with Windows" entry. Another copy may own it, then it stays.
procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Command: String;
begin
  if (Step = usUninstall) and RegQueryStringValue(HKCU, RunKey, 'Luna', Command)
    and (Pos('"' + Lowercase(ExpandConstant('{app}\Luna.exe')) + '"', Lowercase(Command)) = 1) then
  begin
    RegDeleteValue(HKCU, RunKey, 'Luna');
    RegDeleteValue(HKCU, ApprovedKey, 'Luna');
  end;
end;
