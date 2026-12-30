; Drei Pakete aus einer Vorlage. Nicht direkt übersetzen — die .cmd-Dateien im
; Projektordner bauen vorher die Anwendung und geben die Angaben unten mit.
;
;   „Update bauen.cmd", „Komplettpaket bauen.cmd"
;       für den eigenen Gebrauch: enthalten die privaten Plugins, nicht weitergeben
;   „Setup für andere bauen.cmd"
;       für das öffentliche Release: ohne Plugins, mit .NET und allen Modellen
;
;   Quelle    Ordner mit der gebauten Anwendung
;   Ziel      Ordner für das fertige Paket
;   Stand     Datum und Uhrzeit, z. B. 2026-12-23_1432; beim Setup die Versionsnummer
;   Komplett  Komplettpaket und Setup: mit Modellen und Startmenü
;   Setup     nur beim Setup, zusätzlich zu Komplett

#ifndef Quelle
  #error Bitte ueber eine der .cmd-Dateien im Projektordner starten.
#endif

#ifdef Setup
  #define Art "Setup"
#elif defined(Komplett)
  #define Art "Komplett"
#else
  #define Art "Update"
#endif

[Setup]
#ifdef Setup
; Eigene AppId: Das Setup soll die private Installation nicht als seine eigene ansehen.
AppId={{5E0C3B52-7B0E-4C1D-9F57-2D6A8C41E7F3}
AppPublisher=DimschAusD
AppPublisherURL=https://github.com/DimschAusD/TestImage
; Die Sprache richtet sich nach Windows, ohne Nachfrage.
ShowLanguageDialog=no
#else
; Gleiche AppId in beiden Paketen: Daran erkennt das Update den Ordner vom letzten Mal.
AppId={{A2AFE1E0-54A0-4F9A-A2AD-9A56C4E2B6B5}
#endif
AppName=TestImage
AppVersion={#Stand}
AppVerName=TestImage {#Stand}
; Nicht {autopf}: Ohne Administratorrechte ist das der versteckte Ordner AppData.
DefaultDirName={sd}\TestImage
; Den Ordner bei jedem Lauf zeigen, vorbelegt mit dem vom letzten Mal.
DisableDirPage=no
; Sonst hängt Inno Setup an den ausgewählten Ordner still „\TestImage" an.
AppendDefaultDirName=no
AlwaysShowDirOnReadyPage=yes
DirExistsWarning=no
DisableProgramGroupPage=yes
; Ohne Administratorrechte: Die Anwendung schreibt ihren Ordner „Daten" neben die exe.
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.18362
CloseApplications=yes
CloseApplicationsFilter=*.exe,*.dll
RestartApplications=no
SetupIconFile=..\Sternchen.ico
UninstallDisplayIcon={app}\TestImage.exe
WizardStyle=modern
Compression=lzma2/normal
SolidCompression=yes
LZMANumBlockThreads=4
OutputDir={#Ziel}
OutputBaseFilename=TestImage-{#Art}_{#Stand}

[Languages]
#ifdef Setup
; Englisch zuerst: Die erste Sprache gilt, wenn Windows weder deutsch noch englisch ist.
Name: "en"; MessagesFile: "compiler:Default.isl"
#endif
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[CustomMessages]
de.DesktopSymbol=Symbol auf dem Desktop
de.Starten=TestImage starten
de.FremderOrdner=In diesem Ordner liegen schon andere Dateien, aber keine TestImage.exe:%n%n%1%n%nTestImage trotzdem direkt hier hinein installieren?
de.NurMitAdmin=Bitte einen anderen Ordner wählen, zum Beispiel %2.%n%nTestImage speichert Einstellungen und Kopien im eigenen Ordner. Hier wäre das nur mit Administratorrechten möglich:%n%n%1
#ifdef Setup
en.NurMitAdmin=Please choose another folder, for example %2.%n%nTestImage stores its settings and copies in its own folder. Here this would only work with administrator rights:%n%n%1
en.DesktopSymbol=Desktop icon
en.Starten=Start TestImage
en.FremderOrdner=This folder already contains other files, but no TestImage.exe:%n%n%1%n%nInstall TestImage directly into it anyway?
#endif

#ifndef Komplett
[Messages]
WizardSelectDir=Wo liegt TestImage.exe?
SelectDirDesc=Das Update ersetzt die bisherige TestImage.exe und ihre Programmdateien.
SelectDirLabel3=Ordner mit der bisherigen TestImage.exe:
SelectDirBrowseLabel=Mit "Durchsuchen" die bisherige TestImage.exe auswählen, dann auf "Weiter".
; Erscheint bei leerem Feld, noch vor der eigenen Prüfung in NextButtonClick.
InvalidPath=Bitte mit "Durchsuchen" die bisherige TestImage.exe auswählen.
#endif

#ifdef Komplett
[Tasks]
Name: "desktop"; Description: "{cm:DesktopSymbol}"
#endif

[Files]
#ifdef Setup
; Hier „alles": Der Ordner ist frisch veröffentlicht, niemand hat die Anwendung darin gestartet.
Source: "{#Quelle}\*"; DestDir: "{app}"; Excludes: "*.lib"; Flags: ignoreversion recursesubdirs
#else
; Einzeln benannt statt „alles": Im Release-Ordner liegen auch „Daten", ältere Archive und
; gelernte Dateien von diesem Rechner. Die dürfen auf dem anderen nichts überschreiben.
;
; ignoreversion: immer ersetzen. Sonst liesse Inno Setup eine Datei stehen, deren
; Versionsnummer gleich ist, und die ist hier in jedem Build gleich.
Source: "{#Quelle}\TestImage.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Quelle}\*.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Quelle}\*.pdb"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Quelle}\TestImage.deps.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Quelle}\TestImage.runtimeconfig.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Quelle}\Plugins\*.dll"; DestDir: "{app}\Plugins"; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#Quelle}\runtimes\win-x64\*"; DestDir: "{app}\runtimes\win-x64"; Excludes: "*.lib"; Flags: ignoreversion recursesubdirs
#ifdef Komplett
Source: "{#Quelle}\models\*"; DestDir: "{app}\models"; Flags: ignoreversion
#endif
#endif

#ifdef Komplett
[Icons]
Name: "{autoprograms}\TestImage"; Filename: "{app}\TestImage.exe"
Name: "{autodesktop}\TestImage"; Filename: "{app}\TestImage.exe"; Tasks: desktop
#endif

[Run]
Filename: "{app}\TestImage.exe"; Description: "{cm:Starten}"; Flags: postinstall nowait skipifsilent

[Code]
function FehltTestImage(const Ordner: String): Boolean;
begin
  Result := (Ordner = '') or not FileExists(AddBackslash(Ordner) + 'TestImage.exe');
end;

#ifndef Setup
{ Das Setup bringt .NET selbst mit, die beiden privaten Pakete nicht. }
function LaufzeitVorhanden: Boolean;
var
  Fund: TFindRec;
begin
  Result := FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\11.*'), Fund);
  if Result then
    FindClose(Fund);
end;

function InitializeSetup: Boolean;
begin
  Result := True;
  if not LaufzeitVorhanden then
    SuppressibleMsgBox('Auf diesem Rechner fehlt die ".NET 11 Desktop Runtime (x64)".' #13#10 #13#10
      'TestImage wird trotzdem installiert, startet aber erst, wenn sie da ist. '
      + 'Es gibt sie kostenlos bei Microsoft: https://dotnet.microsoft.com/download/dotnet/11.0',
      mbInformation, MB_OK, IDOK);
end;
#endif

#ifdef Komplett
{ Ein gemerkter Ordner unter AppData wird nicht wieder vorgeschlagen, weil er versteckt ist. }
procedure InitializeWizard;
var
  Versteckt: String;
begin
  Versteckt := Lowercase(AddBackslash(ExpandConstant('{localappdata}')));
  if (ExpandConstant('{param:DIR|}') = '') and (Pos(Versteckt, Lowercase(WizardDirValue)) = 1) then
    WizardForm.DirEdit.Text := ExpandConstant('{sd}\TestImage');
end;

function IstLeer(const Ordner: String): Boolean;
var
  Fund: TFindRec;
begin
  Result := True;
  if FindFirst(AddBackslash(Ordner) + '*', Fund) then
  try
    repeat
      if (Fund.Name <> '.') and (Fund.Name <> '..') then
        Result := False;
    until not Result or not FindNext(Fund);
  finally
    FindClose(Fund);
  end;
end;

{ Unter „Programme" und „Windows" dürfte die Anwendung ihren Ordner „Daten" nicht beschreiben. }
function BrauchtAdmin(const Ordner: String): Boolean;
var
  Pfad: String;
begin
  Pfad := Lowercase(AddBackslash(Ordner));
  Result := (Pos(Lowercase(AddBackslash(ExpandConstant('{commonpf64}'))), Pfad) = 1)
    or (Pos(Lowercase(AddBackslash(ExpandConstant('{commonpf32}'))), Pfad) = 1)
    or (Pos(Lowercase(AddBackslash(ExpandConstant('{win}'))), Pfad) = 1);
end;

function AdminHinweis(const Ordner: String): String;
begin
  Result := FmtMessage(CustomMessage('NurMitAdmin'), [Ordner, ExpandConstant('{sd}\TestImage')]);
end;

{ Beim stillen Aufruf (/SILENT) entfällt die Ordnerseite, deshalb die Prüfung auch hier. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if BrauchtAdmin(ExpandConstant('{app}')) then
    Result := AdminHinweis(ExpandConstant('{app}'));
end;

{ Der gewählte Ordner gilt genau so, wie er dasteht. Die Rückfrage verhindert, dass sich
  die Programmdateien versehentlich lose unter fremde Dateien mischen. }
function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = wpSelectDir) and BrauchtAdmin(WizardDirValue) then
  begin
    SuppressibleMsgBox(AdminHinweis(WizardDirValue), mbError, MB_OK, IDOK);
    Result := False;
    Exit;
  end;
  if (CurPageID = wpSelectDir) and FehltTestImage(WizardDirValue) and not IstLeer(WizardDirValue) then
    Result := SuppressibleMsgBox(FmtMessage(CustomMessage('FremderOrdner'), [WizardDirValue]),
      mbConfirmation, MB_YESNO, IDYES) = IDYES;
end;
#else
{ Dateiauswahl statt Ordnerauswahl: Im Ordnerfenster wäre die TestImage.exe nicht zu sehen. }
procedure TestImageExeAuswaehlen(Sender: TObject);
var
  Datei: String;
begin
  Datei := '';
  if GetOpenFileName('Bisherige TestImage.exe auswählen', Datei, WizardDirValue, 'Programmdatei (TestImage.exe)|TestImage.exe', 'exe') then
    WizardForm.DirEdit.Text := ExtractFileDir(Datei);
end;

{ Vorbelegt wird nur ein Ordner, in dem wirklich eine TestImage.exe liegt: der vom letzten
  Mal oder der, in dem dieses Update liegt. Sonst bleibt das Feld leer. }
procedure InitializeWizard;
begin
  WizardForm.DirBrowseButton.OnClick := @TestImageExeAuswaehlen;
  if (ExpandConstant('{param:DIR|}') = '') and FehltTestImage(WizardDirValue) then
  begin
    if not FehltTestImage(ExpandConstant('{src}')) then
      WizardForm.DirEdit.Text := ExpandConstant('{src}')
    else if not WizardSilent then
      WizardForm.DirEdit.Text := '';
  end;
end;

{ Das Update bringt keine Modelle mit. In einem leeren Ordner entstünde eine Anwendung
  ohne Suche, und die alte bliebe daneben unverändert stehen. }
function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = wpSelectDir) and FehltTestImage(WizardDirValue) then
  begin
    SuppressibleMsgBox('Diese Datei gibt es nicht:' #13#10 #13#10
      + AddBackslash(WizardDirValue) + 'TestImage.exe' #13#10 #13#10
      'Bitte mit "Durchsuchen" die bisherige TestImage.exe auswählen.',
      mbError, MB_OK, IDOK);
    Result := False;
  end;
end;

{ Beim stillen Aufruf (/SILENT) entfällt die Ordnerseite, deshalb hier noch einmal. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if FehltTestImage(ExpandConstant('{app}')) then
    Result := 'Diese Datei gibt es nicht: ' + AddBackslash(ExpandConstant('{app}')) + 'TestImage.exe';
end;
#endif
