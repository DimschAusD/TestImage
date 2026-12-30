# CLIP-Modelle

In diesem Ordner erwartet die Anwendung vier Dateien:

| Datei | Grösse | Im Repo |
|---|---|---|
| `clip-vocab.json` | 0,8 MB | ja |
| `clip-merges.txt` | 0,5 MB | ja |
| `clip-vit-b32-vision.onnx` | 335 MB | **nein** |
| `clip-text.onnx` | 242 MB | **nein** |

## Warum die beiden grossen fehlen

GitHub lehnt einzelne Dateien über 100 MB ab. Git LFS wäre technisch möglich, das
Freikontingent liegt aber bei 1 GB Übertragung im Monat — ein einziger Klon fräse ein
Drittel davon.

## Was ohne sie passiert

Der Build läuft durch und meldet eine Warnung. Der Bildbetrachter, die Dublettensuche
über Byte-, SHA- und Grauwert-Vergleich und die Konturansicht arbeiten
vollständig. Aus bleibt allein, was CLIP braucht: die Begriffssuche, „Ähnliche Bilder"
und das Sortieren nach gelernten Vorlieben.

## Woher man sie bekommt

Es sind die nach ONNX exportierten Gewichte von **CLIP ViT-B/32** (OpenAI, MIT-Lizenz) —
der Bildteil und der Textteil getrennt. Zwei Wege:

1. Aus dem Anhang von [Release v2x.0.72.254](https://github.com/DimschAusD/TestImage/releases/tag/v2x.0.72.254)
   herunterladen — dort hängen beide Dateien einzeln. Release-Anhänge erlauben bis 2 GB
   je Datei und zählen nicht auf die Repo-Grösse.

   Der Verweis geht bewusst auf dieses eine Release und nicht auf `latest`: Die Gewichte
   ändern sich nicht und liegen deshalb nur dort. Spätere Releases bringen sie
   nur im Setup mit, nicht einzeln — unter `latest` wären sie also nicht zu finden.
2. Selbst exportieren, aus `openai/clip-vit-base-patch32` auf Hugging Face. Die beiden
   Ausgaben müssen genau so heissen wie oben.

Die Dateien danach in diesen Ordner legen und neu bauen. Der Bauvorgang kopiert sie
neben die Anwendung.

# Personen-Erkenner (freiwillig)

| Datei | Grösse | Im Repo |
|---|---|---|
| `yolox_s.onnx` | 34 MB | **nein** |

Damit blendet „Ähnliche Form" Treffer aus, auf denen keine Person zu sehen ist,
wenn das gewählte Bild eine zeigt. Ohne die Datei sucht „Ähnliche Form" wie
gehabt, nur ohne diesen Filter.

Es ist YOLOX-S von Megvii (Apache-2.0), unverändert aus dem offiziellen Release:
[yolox_s.onnx im Release 0.1.1rc0](https://github.com/Megvii-BaseDetection/YOLOX/releases/download/0.1.1rc0/yolox_s.onnx).
SHA-256 zum Nachprüfen:
`C5C2D13E59AE883E6AF3B45DAEA64AF4833A4951C92D116EC270D9DDBE998063`.
In diesen Ordner legen und neu bauen — oder direkt in den Ordner `models` neben
der `TestImage.exe`.

# Körperpunkte für „Ähnliche Form" (freiwillig)

| Datei | Grösse | Im Repo |
|---|---|---|
| `rtmpose-m_body7.onnx` | 54 MB | **nein** |

„Ähnliche Form" ordnet seine Kandidaten nach Körperhaltung. Dafür
setzt dieses Modell 17 Körperpunkte in die Personenrahmen von YOLOX — es braucht
also auch `yolox_s.onnx`.

Es ist RTMPose-m (body7, 256×192) von OpenMMLab (Apache-2.0). Die Datei steckt als
`end2end.onnx` im offiziellen Paket
[rtmpose-m_simcc-body7_pt-body7_420e-256x192-e48f03d0_20230504.zip](https://download.openmmlab.com/mmpose/v1/projects/rtmposev1/onnx_sdk/rtmpose-m_simcc-body7_pt-body7_420e-256x192-e48f03d0_20230504.zip)
(51 MB); unverändert entpacken und in `rtmpose-m_body7.onnx` umbenennen.
SHA-256 der entpackten Datei:
`5C0A4BF67953E6D2AC43CE15E77DC9D5D354AE18430A47D2C5963A7BC5683E3C`.

## Zweite Stufe (freiwillig)

| Datei | Grösse | Im Repo |
|---|---|---|
| `rtmpose-l_body7.onnx` | 111 MB | **nein** |

Liegt diese Datei daneben, setzt RTMPose-l jede Figur ein zweites Mal, bei der
RTMPose-m unsicher ist oder Punkte rät — rund die Hälfte der Figuren. Das grössere
Modell sieht die Figur feiner (288×384 statt 192×256) und erfindet seltener Glieder,
etwa Beine, die vom Bildrand oder Wasser verdeckt sind. Es kostet gut viermal so viel
Rechenzeit je Figur; ohne die Datei bleibt es bei m allein. Mit dem Haltungs-Plugin
(`lib\LIESMICH.md`) setzt RTMPose-l jede Figur, dafür nur einmal.

Es ist RTMPose-l (body7, 384×288) von OpenMMLab (Apache-2.0), als `end2end.onnx`
im offiziellen Paket
[rtmpose-l_simcc-body7_pt-body7_420e-384x288-3f5a1437_20230504.zip](https://download.openmmlab.com/mmpose/v1/projects/rtmposev1/onnx_sdk/rtmpose-l_simcc-body7_pt-body7_420e-384x288-3f5a1437_20230504.zip)
(104 MB); unverändert entpacken und in `rtmpose-l_body7.onnx` umbenennen.
SHA-256 der entpackten Datei:
`62425AFFC6B9EDBA8F8A65F55F5E278FEC5D905D0C90578E0F8503BDF3954587`.
