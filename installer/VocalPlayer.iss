; Built by scripts\package.ps1, which passes AppVersion, Source and Output.
; For testing the removal of personal data, Id and DataFolder can be replaced so that real data is never touched.
#ifndef Id
	#define Id "VocalPlayer"
#endif
#ifndef DataFolder
	#define DataFolder "VocalPlayer"
#endif
#ifndef BaseName
	#define BaseName "VocalPlayer-Setup-win-x64"
#endif

[Setup]
AppId={#Id}
AppName=Vocal Player
AppVersion={#AppVersion}
AppVerName=Vocal Player {#AppVersion}
AppPublisher=Vocal Player
VersionInfoVersion={#NumericVersion}
; For the current user only, so no administrator is needed.
PrivilegesRequired=lowest
DefaultDirName={autopf}\Vocal Player
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\VocalPlayer.exe
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
; The player holds this mutex while it runs.
AppMutex=VocalPlayer
ShowLanguageDialog=yes
UsePreviousLanguage=no
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
LZMAUseSeparateProcess=yes
LZMANumBlockThreads=4
OutputDir={#Output}
OutputBaseFilename={#BaseName}

[Languages]
; The names are also the codes that the player reads from language.txt.
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ro"; MessagesFile: "Romanian.isl"

[Messages]
; Plainer and more polite than the community translation, for everything a normal installation shows.
ro.SetupAppRunningError=%1 este deschis.%n%nÎnchideți programul, apoi apăsați OK pentru a continua sau Anulare pentru a renunța.
ro.UninstallAppRunningError=%1 este deschis.%n%nÎnchideți programul, apoi apăsați OK pentru a continua sau Anulare pentru a renunța.
ro.ExitSetupTitle=Renunțați la instalare?
ro.ExitSetupMessage=Instalarea nu s-a terminat. Dacă renunțați acum, programul nu va fi instalat.%n%nPuteți porni instalarea din nou oricând.%n%nRenunțați la instalare?
ro.ButtonInstall=&Instalare
ro.ButtonCancel=Anulare
ro.ButtonFinish=&Terminare
ro.ButtonBrowse=&Răsfoire...
ro.ButtonWizardBrowse=&Răsfoire...
ro.ButtonNewFolder=&Dosar nou
ro.SelectLanguageTitle=Limba
ro.SelectLanguageLabel=Alegeți limba pentru instalare și pentru program:
en.SelectLanguageTitle=Language
en.SelectLanguageLabel=Choose the language for the installation and the program:
ro.ClickNext=Apăsați Continuă pentru a merge mai departe sau Anulare pentru a renunța.
ro.WizardSelectDir=Alegeți locul instalării
ro.SelectDirDesc=Unde doriți să instalați [name]?
ro.SelectDirLabel3=[name] va fi instalat în dosarul de mai jos.
ro.SelectDirBrowseLabel=Apăsați Continuă pentru a merge mai departe. Pentru a alege alt dosar, apăsați Răsfoire.
ro.DiskSpaceGBLabel=Sunt necesari cel puțin [gb] GB de spațiu liber.
ro.DiskSpaceMBLabel=Sunt necesari cel puțin [mb] MB de spațiu liber.
ro.DiskSpaceWarningTitle=Spațiu insuficient
ro.DiskSpaceWarning=Sunt necesari cel puțin %1 KB de spațiu liber, dar sunt disponibili doar %2 KB.%n%nDoriți să continuați oricum?
ro.DirExistsTitle=Dosarul există deja
ro.DirExists=Dosarul:%n%n%1%n%nexistă deja. Doriți să instalați programul în el?
ro.WizardSelectTasks=Opțiuni suplimentare
ro.SelectTasksDesc=Ce doriți în plus?
ro.SelectTasksLabel2=Alegeți opțiunile dorite, apoi apăsați Continuă.
ro.WizardReady=Totul este pregătit
ro.ReadyLabel1=[name] poate fi instalat pe acest calculator.
ro.ReadyLabel2a=Apăsați Instalare pentru a începe sau Înapoi pentru a schimba opțiunile.
ro.ReadyLabel2b=Apăsați Instalare pentru a începe.
ro.ReadyMemoDir=Locul instalării:
ro.ReadyMemoTasks=Opțiuni suplimentare:
ro.WizardPreparing=Pregătirea instalării
ro.PreparingDesc=Se pregătește instalarea [name].
ro.WizardInstalling=Se instalează
ro.InstallingLabel=Așteptați până când [name] este instalat pe calculator.
ro.FinishedHeadingLabel=[name] a fost instalat
ro.FinishedLabelNoIcons=Instalarea s-a terminat.
ro.FinishedLabel=Instalarea s-a terminat. Găsiți programul în meniul Start.
ro.ClickFinish=Apăsați Terminare pentru a închide această fereastră.
ro.SetupAborted=Instalarea nu s-a terminat.%n%nRemediați problema și porniți instalarea din nou.
ro.AbortRetryIgnoreSelectAction=Alegeți ce doriți să faceți
ro.AbortRetryIgnoreRetry=Încercați din &nou
ro.AbortRetryIgnoreIgnore=&Ignorați eroarea și continuați
ro.AbortRetryIgnoreCancel=Renunțați la instalare
ro.RetryCancelSelectAction=Alegeți ce doriți să faceți
ro.RetryCancelRetry=Încercați din &nou
ro.RetryCancelCancel=Anulare
ro.StatusClosingApplications=Se închid programele...
ro.StatusCreateDirs=Se creează dosarele...
ro.StatusExtractFiles=Se copiază fișierele...
ro.StatusCreateIcons=Se creează scurtăturile...
ro.StatusCreateRegistryEntries=Se înregistrează programul...
ro.StatusSavingUninstall=Se salvează informațiile pentru dezinstalare...
ro.StatusRunProgram=Se finalizează instalarea...
ro.StatusRollback=Se anulează modificările...
ro.ConfirmUninstall=Sigur doriți să eliminați %1 de pe calculator?
ro.UninstallStatusLabel=Așteptați până când %1 este eliminat de pe calculator.
ro.UninstalledAll=%1 a fost eliminat de pe calculator.
ro.UninstalledMost=%1 a fost dezinstalat.%n%nUnele fișiere nu au putut fi șterse. Le puteți șterge manual.
ro.WizardUninstalling=Dezinstalare
ro.StatusUninstalling=Se dezinstalează %1...

[CustomMessages]
en.DesktopShortcut=Put a shortcut on the desktop
ro.DesktopShortcut=Adaugă o scurtătură pe desktop
en.StartNow=Start Vocal Player
ro.StartNow=Pornește Vocal Player
en.RemoveData=Also delete your movie history, settings, stored narration and downloaded voices?%n%nYour movies are not touched.
ro.RemoveData=Ștergeți și istoricul filmelor, setările, narațiunea salvată și vocile descărcate?%n%nFilmele dumneavoastră nu sunt atinse.

[Tasks]
Name: "desktop"; Description: "{cm:DesktopShortcut}"

[InstallDelete]
; An older version's files must not mix with the new ones. Personal data and downloaded voices are elsewhere.
Type: filesandordirs; Name: "{app}\libvlc"
Type: filesandordirs; Name: "{app}\tts"

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\Vocal Player"; Filename: "{app}\VocalPlayer.exe"
Name: "{autodesktop}\Vocal Player"; Filename: "{app}\VocalPlayer.exe"; Tasks: desktop

[Run]
Filename: "{app}\VocalPlayer.exe"; Description: "{cm:StartNow}"; Flags: postinstall nowait skipifsilent

[UninstallDelete]
Type: files; Name: "{app}\language.txt"
; LibVLC writes its plugin cache here.
Type: filesandordirs; Name: "{app}\libvlc"

[Code]
procedure CurStepChanged(CurStep: TSetupStep);
begin
	if CurStep = ssPostInstall then
		SaveStringToFile(ExpandConstant('{app}\language.txt'), ActiveLanguage, False);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
	Data: String;
begin
	if CurUninstallStep <> usPostUninstall then Exit;
	Data := ExpandConstant('{localappdata}\{#DataFolder}');
	{ Silent uninstallation keeps the data. }
	if not DirExists(Data) or (SuppressibleMsgBox(CustomMessage('RemoveData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) <> IDYES) then Exit;
	DelTree(Data + '\settings.json*', False, True, False);
	DelTree(Data + '\history.db*', False, True, False);
	DelTree(Data + '\error.log', False, True, False);
	DelTree(Data + '\cache', True, True, True);
	{ scripts\get-tts.ps1 puts the speech engine of a developer here. }
	if not DirExists(Data + '\tts\python') then DelTree(Data + '\tts', True, True, True);
	RemoveDir(Data);
end;
