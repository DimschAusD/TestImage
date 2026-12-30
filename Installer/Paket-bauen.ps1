# Baut TestImage frisch als Release und packt es in einen Installer unter „Pakete".
# Gestartet über „Update bauen.cmd", „Komplettpaket bauen.cmd" (beide privat, mit Plugins)
# und „Setup für andere bauen.cmd" (fürs öffentliche Release, ohne Plugins).
param(
    [ValidateSet('Update', 'Komplett', 'Setup')] [string] $Art = 'Update',
    [switch] $OhneExplorer
)

$ErrorActionPreference = 'Stop'
$projekt = Split-Path $PSScriptRoot -Parent
$release = Join-Path $projekt 'bin\Release\net11.0-windows10.0.18362.0'
$pakete = Join-Path $projekt 'Pakete'
$modellStand = Join-Path $pakete 'Modelle im letzten Komplettpaket.txt'

function Beende-MitFehler([string] $text) {
    Write-Host ''
    Write-Host "FEHLER: $text" -ForegroundColor Red
    exit 1
}

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { Beende-MitFehler 'Inno Setup 6 ist nicht installiert (https://jrsoftware.org).' }

function Baue-Setup {
    # Die Nummer steht nur an einer Stelle, in der Anwendung selbst.
    $quelltext = Get-Content (Join-Path $projekt 'AufgabeViewModel.cs') -Raw -Encoding UTF8
    if ($quelltext -notmatch 'string Version \{ get; set; \} = "(v[\w.]+) ') { Beende-MitFehler 'Die Versionsnummer steht nicht mehr in AufgabeViewModel.cs.' }
    $version = $Matches[1]

    $modellNamen = 'clip-vit-b32-vision.onnx', 'clip-text.onnx', 'yolox_s.onnx', 'rtmpose-m_body7.onnx', 'rtmpose-l_body7.onnx'
    $fehlend = $modellNamen | Where-Object { -not (Test-Path (Join-Path $projekt "models\$_")) }
    if ($fehlend) { Beende-MitFehler "Diese Modelle fehlen in models\: $($fehlend -join ', ')" }

    $quelle = Join-Path $pakete 'Setup-Zwischenstand'
    if (Test-Path $quelle) { Remove-Item $quelle -Recurse -Force }

    Write-Host "1/2  Baue TestImage $version mit .NET ..."
    & dotnet publish (Join-Path $projekt 'TestImage.csproj') -c Release -r win-x64 --self-contained true `
        -p:SatelliteResourceLanguages=de -o $quelle -clp:ErrorsOnly -nologo
    if ($LASTEXITCODE -ne 0) { Beende-MitFehler 'Der Build ist gescheitert, es wurde kein Setup gebaut.' }
    New-Item -ItemType Directory -Force (Join-Path $quelle 'models') | Out-Null
    Copy-Item (Join-Path $projekt 'models\LIESMICH.md') (Join-Path $quelle 'models')

    # „dotnet publish -r" lässt einen weiteren Ausgabeordner samt Modellen zurück.
    $rest = Join-Path $release 'win-x64'
    if ((Test-Path $rest) -and -not (Test-Path (Join-Path $rest 'Daten'))) { Remove-Item $rest -Recurse -Force }

    # Die privaten Plugins dürfen nie hinaus, weder als Datei noch als Verweis.
    $privat = @(Get-ChildItem $quelle -Recurse -File | Where-Object { $_.Name -match '^(Ocr|Haltung)\.' })
    if ($privat -or (Select-String -Path (Join-Path $quelle 'TestImage.deps.json') -Pattern '(Ocr|Haltung)\.Vertrag' -Quiet)) {
        Beende-MitFehler 'Ein privates Plugin ist im Setup gelandet. Es wurde nichts gepackt.'
    }

    Write-Host '2/2  Packe das Setup, das dauert ein paar Minuten ...'
    & $iscc /Qp "/DQuelle=$quelle" "/DZiel=$pakete" "/DStand=$version" /DKomplett /DSetup (Join-Path $PSScriptRoot 'TestImage.iss')
    if ($LASTEXITCODE -ne 0) { Beende-MitFehler 'Inno Setup konnte das Setup nicht bauen.' }
    Remove-Item $quelle -Recurse -Force

    $paket = Join-Path $pakete "TestImage-Setup_$version.exe"
    Write-Host ''
    Write-Host ('Fertig: {0} ({1:N0} MB)' -f $paket, ((Get-Item $paket).Length / 1MB)) -ForegroundColor Green
    Write-Host "SHA-256: $((Get-FileHash $paket -Algorithm SHA256).Hash)"
    if (-not $OhneExplorer) { & explorer.exe "/select,`"$paket`"" }
    exit 0
}

if ($Art -eq 'Setup') { Baue-Setup }

# Eine laufende Anwendung sperrt ihre Dateien, der Build bräche mitten im Kopieren ab.
$offen = Get-Process TestImage -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($release, [StringComparison]::OrdinalIgnoreCase) }
if ($offen) { Beende-MitFehler 'TestImage läuft gerade aus dem Release-Ordner. Bitte schliessen und noch einmal starten.' }

Write-Host '1/2  Baue TestImage (Release) ...'
& dotnet build (Join-Path $projekt 'TestImage.csproj') -c Release --no-incremental -clp:ErrorsOnly -nologo
if ($LASTEXITCODE -ne 0) { Beende-MitFehler 'Der Build ist gescheitert, es wurde kein Paket gebaut.' }

# Name, Grösse und Änderungszeit genügen; für Prüfsummen wären 800 MB zu lesen.
$modelle = Get-ChildItem (Join-Path $release 'models') -File | Sort-Object Name |
    ForEach-Object { '{0}|{1}|{2:yyyy-MM-dd HH:mm:ss}' -f $_.Name, $_.Length, $_.LastWriteTimeUtc }

Write-Host "2/2  Packe das $Art-Paket ..."
New-Item -ItemType Directory -Force $pakete | Out-Null
$stand = Get-Date -Format 'yyyy-MM-dd_HHmm'
$angaben = @('/Qp', "/DQuelle=$release", "/DZiel=$pakete", "/DStand=$stand")
if ($Art -eq 'Komplett') { $angaben += '/DKomplett' }
& $iscc @angaben (Join-Path $PSScriptRoot 'TestImage.iss')
if ($LASTEXITCODE -ne 0) { Beende-MitFehler 'Inno Setup konnte das Paket nicht bauen.' }

$paket = Join-Path $pakete "TestImage-${Art}_$stand.exe"
Write-Host ''
Write-Host ('Fertig: {0} ({1:N0} MB)' -f $paket, ((Get-Item $paket).Length / 1MB)) -ForegroundColor Green

if ($Art -eq 'Komplett') {
    Set-Content $modellStand $modelle -Encoding UTF8
}
elseif ((Test-Path $modellStand) -and (Compare-Object @(Get-Content $modellStand -Encoding UTF8) @($modelle))) {
    Write-Host ''
    Write-Host 'ACHTUNG: Die KI-Modelle haben sich seit dem letzten Komplettpaket geändert.' -ForegroundColor Yellow
    Write-Host 'Das Update enthält sie nicht. Bitte einmal "Komplettpaket bauen.cmd" nehmen.' -ForegroundColor Yellow
}

if (-not $OhneExplorer) { & explorer.exe "/select,`"$paket`"" }
exit 0
