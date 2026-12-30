# TestImage

> **In English.** A fast image culling tool for Windows: flip through a folder
> with the arrow keys and sort out what you don't want to keep — without
> touching the mouse.
>
> **→** next image · **←** previous · **↓** move it out (into the subfolder
> `kein_Fav`) · **↑** bring it back, or undo the last move
>
> Nothing is deleted. Every move goes into a subfolder and can be undone.
>
> Also included:
> - **Duplicate finder** — byte-exact, SHA-256 across a whole folder, or a
>   perceptual hash that also finds resized and recompressed copies
> - **File checks** — flags corrupt files, wrong extensions and truncated
>   downloads
> - **Edge view** — a Sobel edge image with adjustable threshold that reveals
>   faint watermarks
> - **Content search** *(optional, needs two CLIP model files)* — search an
>   indexed folder by what the pictures show, find similar images and series
>
> The user interface, the source code and the rest of this README are in
> German. The keyboard workflow needs no words, though — **F1** in the app lists
> all shortcuts.
>
> **Install:** Windows 10 (1903) or later, 64-bit. Download
> `TestImage-Setup_….exe` from [Releases](https://github.com/DimschAusD/TestImage/releases)
> and run it. It brings .NET and all model files along, needs no administrator
> rights and no internet connection. The file is not signed, so Windows may warn
> you: choose *More info*, then *Run anyway*.

**Bilder durchsehen und Unerwünschtes aussortieren — mit den Pfeiltasten, ohne
die Hand von der Tastatur zu nehmen.**

Dafür ist das Programm gebaut. Wer mehrere hundert Bilder in einem Ordner hat und
entscheiden muss, was bleibt, sitzt sonst stundenlang mit der Maus davor. Hier
liegt eine Hand auf den vier Pfeiltasten, und das reicht:

| Taste | |
|---|---|
| **→** | nächstes Bild |
| **←** | voriges Bild |
| **↓** | weg damit — das Bild wandert nach `kein_Fav` |
| **↑** | zurückholen, sonst die letzte Verschiebung rückgängig |

Verschoben wird in einen Unterordner, nicht gelöscht. Jeder Griff lässt sich
zurücknehmen.

![Die Normalansicht: das Bild in der Mitte, die Miniaturleiste darunter, links
die Prüf-Ampel](docs/normalansicht.png)

Und dasselbe Bild im Vollbild — nichts als das Bild, Zoom mit dem Mausrad. Die
Pfeiltasten tun hier dasselbe, nur ohne sichtbare Rückmeldung:

![Vollbildansicht](docs/vollbild.png)

Alles Weitere — Dubletten, Prüfungen, Konturansicht, Begriffssuche — ist Beiwerk
für den Fall, dass das blosse Ansehen nicht reicht.

Quelltext und Kommentare sind auf Deutsch.

## Was er sonst noch kann

**Weitere Ablagen**
`↓` legt nach `kein_Fav`, `B` oder `Umschalt+↓` nach `Besonders`, `K` nach
`KI_Fehler`. Dazu gibt es `Doppelt` und `Wasserzeichen`. Aus jeder dieser
Ablagen führt ein Knopf wieder eine Ebene höher.

**Alle Tastenkürzel** stehen im Programm selbst unter **F1**.

**Dubletten finden**
Drei Wege, von streng zu tolerant:

| Verfahren | tut |
|---|---|
| <img src="docs/symbol-ein-gleicher.svg" width="18" alt=""> Byte-Vergleich | sucht dasselbe Bild — Byte für Byte, ohne Toleranz |
| <img src="docs/symbol-viele-gleiche.svg" width="18" alt=""> SHA256 | durchsucht den ganzen Ordner ohne Anfragebild und stellt zusammen, was doppelt liegt |
| <img src="docs/symbol-ungefaehr-gleich.svg" width="18" alt=""> Grauwert-Hash | sucht dasselbe Bild, auch in anderer Grösse oder Qualität — 8×8 Graustufen, bis zu 10 von 64 Bit dürfen abweichen |

![Byte-Duplikate aufräumen: verglichen wird ein Dubletten-Ordner gegen einen
Referenzbestand, der unangetastet bleibt](docs/Dublettensuche.png)

**Bilder prüfen**
Auf Wunsch wird jedes angezeigte Bild geprüft. Das Ergebnis steht als Ampel neben
dem Bild:

| Prüfung | schlägt an bei |
|---|---|
| Datei lesbar | beschädigten oder gesperrten Dateien |
| Dateikopf passt zur Endung | einem PNG, das `.jpg` heisst |
| Decoder liefert ein Bild | Formaten, die Windows nicht kennt |
| Abgebrochener Download | fehlender Endkennung (`EOI`, `IEND`, `RIFF`), einem Decoder-Fehler, oder einer letzten Bildzeile, die zu über 90 % aus exaktem Mittelgrau besteht — so endet ein JPEG, dessen Übertragung mittendrin abbrach |
| Leere Datei | 0 Byte |

**Konturansicht**
Zeigt statt des Bildes sein Kantenbild (Sobel) mit einstellbarer Schwelle. Macht
schwache Aufdrucke und Wasserzeichen sichtbar.

**Begriffssuche** *(braucht die zwei CLIP-Modelldateien; das Setup bringt sie mit)*
Ein einmal indizierter Ordner lässt sich danach nach **Inhalt** durchsuchen, nicht
nur nach Dateinamen. Der Index liegt im Ordner selbst und wandert mit ihm mit.

| | |
|---|---|
| **Freitextsuche** | „zwei Personen am Strand" eintippen. Auf Deutsch — ein Übersetzer davor bildet die Anfrage auf das englische Vokabular des Modells ab. |
| **Erkannte Begriffe** | Zu jedem Bild werden Begriffe vorgeschlagen, anklickbar als Suchanfrage. |
| **Heatmap** | Zeigt im Bild, *wo* ein Begriff sitzt — nützlich, um zu sehen, ob das Modell das Richtige gemeint hat. |
| **Ähnliche Bilder** | Bilder mit ähnlichem Aufbau oder Motiv finden. Löst die grobe Perceptual-Hash-Suche ab. |
| **Serien finden** | Zusammengehörige Bilder eines Satzes aufspüren. |

Die Treffer landen in einer Liste; über „In Liste übernehmen" wird die
Navigation auf genau diese Bilder eingedampft — danach blättert man mit den
Pfeiltasten nur noch durch sie.

![Begriffssuche: oben die zum Bild erkannten Begriffe zum Anklicken, unten die
Treffer mit ihrer Übereinstimmung](docs/begriffssuche.png)

**Sortieren nach gelernten Vorlieben** — ⚠️ **in Arbeit, etwa zu 10 % fertig**
Die Idee: Der Ordner wird nach den bisherigen Entscheidungen geordnet,
wahrscheinlicher Ausschuss zuerst. Gelernt wird aus dem Ordner selbst und seinem
`kein_Fav`. Das steckt noch in der Erprobung und liefert keine verlässlichen
Ergebnisse — wer es ausprobiert, sollte den Vorschlägen nicht trauen. Verschoben
wird dabei nichts.

## Installieren

Vorausgesetzt ist **Windows 10 (Build 18362) oder neuer**, 64 Bit.

1. `TestImage-Setup_….exe` aus den [Releases](https://github.com/DimschAusD/TestImage/releases)
   herunterladen und starten.
2. Ordner bestätigen (vorgeschlagen ist `C:\TestImage`), fertig. `C:\Programme`
   geht nicht: Dort dürfte die Anwendung ihre Daten nur mit Administratorrechten
   speichern.

Das Setup bringt alles mit, auch .NET und die Modelle für die Suche. Es braucht
weder Administratorrechte noch eine Internetverbindung.

**Windows warnt beim Start?** Die Datei ist nicht signiert, deshalb meldet sich
unter Umständen „Der Computer wurde durch Windows geschützt". Weiter geht es über
**Weitere Informationen** und **Trotzdem ausführen**.

### Ohne Installation, aus dem ZIP

1. Einmalig die **[.NET 11 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/11.0)**
   installieren — bei „Run desktop apps" die Fassung für **x64**. Ohne sie
   startet die Anwendung nicht.
2. Das ZIP aus den [Releases](https://github.com/DimschAusD/TestImage/releases)
   in einen eigenen Ordner auspacken, nicht unter `C:\Programme`, und
   `TestImage.exe` starten.

Das ZIP enthält die grossen Modelldateien nicht.

Die zwei Modelldateien liegen nur im ersten Release,
[v2x.0.72.254](https://github.com/DimschAusD/TestImage/releases/tag/v2x.0.72.254),
einzeln zum Herunterladen — sie ändern sich nicht und passen zu jeder späteren
Fassung. Sie gehören in einen Unterordner `models` **neben** die `TestImage.exe`:

```
TestImage\
├─ TestImage.exe
└─ models\
   ├─ clip-vit-b32-vision.onnx     335 MB
   ├─ clip-text.onnx               242 MB
   ├─ clip-vocab.json              (schon im ZIP)
   └─ clip-merges.txt              (schon im ZIP)
```

Ohne die beiden grossen Dateien läuft alles Übrige unverändert — nur die
Begriffssuche bleibt aus.

## Wo die Anwendung ihre Daten ablegt

**Nichts** in der Registrierung, **nichts** unter `AppData`. (Nur das Setup trägt
sich bei Windows in die Liste der installierten Apps ein.) Gemerkt wird an zwei
Orten:

**Im Ordner `Daten` neben der `TestImage.exe`:**

```
Daten\
├─ einstellungen.json            die Einstellungen
├─ index.ordner.json             welche Ordner indiziert sind
├─ wasserzeichen.masken.json     die gelernten Wasserzeichen-Muster
├─ fav.profile.json              die gelernten Vorlieben
├─ Handyspiegel\                 die Spiegelkopien vom Handy
└─ TestImage-Fehler.log          das Fehlerprotokoll, falls etwas schiefging
```

Der `Handyspiegel` kann viele Gigabyte gross werden: Für die Dublettensuche auf dem
Handy liegt dort eine Kopie jeder verglichenen Datei. Wie viel es gerade ist, steht
in der Dubletten-Ansicht unter dem Dubletten-Ordner.

Ein Ordner für alles, was dieser Rechner gelernt hat: Eine neue Fassung lässt
sich über die alte installieren oder entpacken, ohne dass etwas davon ersetzt wird. Ältere
Fassungen legten diese Dateien lose neben die `TestImage.exe`; beim ersten Start
holt die Anwendung sie selbst in den Ordner `Daten`.

**In jedem Bilderordner**, sobald man ihn indiziert, auf Wasserzeichen prüft oder
den Text lesen lässt:

```
.bildindex.clip.json          die Bildmerkmale dieses Ordners
.bildwasserzeichen.json       die Wasserzeichen-Befunde dieses Ordners
.bildocr.json                 der erkannte Text dieses Ordners
.bildpersonen.json            wo auf den Bildern Personen sind („Ähnliche Form")
.bildhaltung.json             Körperpunkte der Personen, für die Haltung („Ähnliche Form")
```

Sie liegen mit Absicht dort und nicht bei der Anwendung: So wandern sie mit,
wenn du den Bilderordner verschiebst oder auf eine andere Platte kopierst, und
müssen nicht neu gerechnet werden. Sie sind auch nicht versteckt — so sieht man
beim Durchblättern im Explorer, welche Ordner schon bearbeitet sind.

## Deinstallieren

**Mit Setup installiert:** in Windows unter **Einstellungen › Apps** deinstallieren.
Der Ordner `Daten` bleibt stehen, damit nichts Gelerntes verloren geht; wer ihn
nicht mehr braucht, löscht ihn von Hand.

**Aus dem ZIP:** den ausgepackten Ordner löschen. Das war es — es gibt keine
Einträge in der Registrierung und nichts unter `AppData`.

**Was in beiden Fällen liegen bleibt:** die Cache-Dateien in jedem Bilderordner, den du bearbeitet
hast. Wer sie loswerden will, sucht im Explorer nach

```
.bildindex.clip.json
.bildwasserzeichen.json
.bildocr.json
.bildpersonen.json
.bildhaltung.json
```

und löscht die Treffer. **`.bildocr.json` sollte man dabei nicht vergessen** —
darin steht der erkannte Text im Klartext.

## Bauen

Vorausgesetzt sind **Windows 10 (Build 18362) oder neuer** und das
**.NET 11 SDK**.

```
git clone https://github.com/DimschAusD/TestImage.git
cd TestImage
dotnet build
```

Das war es — alle Abhängigkeiten kommen über NuGet, es gibt nichts von Hand
nachzuinstallieren.

### Ein Verteilpaket bauen

**Das Setup:** `Setup für andere bauen.cmd` doppelklicken. Nötig sind
[Inno Setup 6](https://jrsoftware.org/isinfo.php) und alle fünf `.onnx`-Dateien in
`models\` (woher: [`models/LIESMICH.md`](models/LIESMICH.md)). Das Ergebnis liegt in
`Pakete\`.

**Das ZIP:**

```
dotnet publish TestImage.csproj -c Release -r win-x64 --self-contained false -o veroeffentlichung
```

Das `-r win-x64` ist wichtig und keine Feinheit: Ohne festgelegte Plattform
kopiert der Build die nativen Teile der ONNX-Laufzeit für **alle** Systeme mit
— iOS, Android, macOS, Linux, ARM. Das sind 149 MB, die unter Windows nie
angefasst werden. Mit der Angabe bleibt das Paket bei rund 37 MB.

### Die CLIP-Modelle

Der Build läuft auch ohne sie durch und meldet nur eine Warnung. Ohne die Modelle
fehlen die Begriffssuche, „schema-ähnlich" und das Sortieren nach Vorlieben —
Betrachter, Dublettensuche, Prüfung und Konturansicht arbeiten vollständig.

Die beiden Gewichtsdateien sind zusammen rund 580 MB und liegen deshalb nicht im
Repo; GitHub lehnt einzelne Dateien über 100 MB ab. Woher man sie bekommt, steht
in [`models/LIESMICH.md`](models/LIESMICH.md).

## Aufbau

| Ordner | Inhalt |
|---|---|
| `Ansichten/` | Normalansicht, Vollbild, Dublettenansicht |
| `Bildersuche/` | Index, Wasserzeichen, Farbsignatur, WPF-Brücke |
| `Converters/` | Wertwandler für die Bindungen |
| `Geraete/` | liest aus der Registrierung, ob Kamera oder Mikrofon in Benutzung sind |
| `Images/` | `Symbole.xaml` — alle Symbole als Zeichnungen, kein PNG |
| `ImageMatching.Core/` | Bildvergleich ohne WPF: Sobel, dHash, Index |
| `ImageMatching.Cnn/` | CLIP über ONNX Runtime, Tagger, Übersetzer |

`ImageMatching.Core` und `ImageMatching.Cnn` kennen kein WPF und sind für sich
verwendbar.

## Fremde Bestandteile

| Paket | Lizenz |
|---|---|
| CommunityToolkit.Mvvm | MIT |
| Microsoft.Xaml.Behaviors.Wpf | MIT |
| Microsoft.ML.OnnxRuntime | MIT |
| System.Drawing.Common | MIT |
| CLIP ViT-B/32 (Modellgewichte) | MIT, OpenAI |
| Microsoft.Windows.SDK.NET, WinRT.Runtime (über das Zielframework) | [Windows SDK](https://aka.ms/WinSDKLicenseURL); WinRT.Runtime aus C#/WinRT, MIT |
| YOLOX-S (Modellgewichte, freiwillig, im Setup enthalten) | Apache-2.0, Megvii |
| RTMPose-m und -l (Modellgewichte, freiwillig, im Setup enthalten) | Apache-2.0, OpenMMLab |
| .NET 11 (nur im Setup enthalten) | MIT |

Copyright-Vermerke und Lizenztexte stehen in
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt); das Verteilpaket bringt sie
mit, dazu unter `lizenzen\` die Hinweise von ONNX Runtime und Community Toolkit auf
deren eigene Fremdteile.

Alle Symbole sind selbst gezeichnet oder Zeichen der mit Windows gelieferten
Schriften Segoe UI Symbol und Segoe MDL2 Assets. Es liegt keine fremde Grafik im
Repo.

## Lizenz

MIT — siehe [LICENSE](LICENSE).

Privates Hobbyprojekt, Nutzung auf eigene Gefahr. Es besteht keine Gewährleistung
und keine Haftung; Einzelheiten in der [LICENSE](LICENSE).
