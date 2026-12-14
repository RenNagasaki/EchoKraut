---
tagline: Vertont die unvertonten NPC-Dialoge von Final Fantasy XIV per Sprachsynthese.
summary: Echokraut ist ein kostenloses, inoffizielles Dalamud-Plugin für Final Fantasy XIV. Es vertont NPC-Dialoge, Kampfdialoge, Sprechblasen und Chat mit einer lokalen oder entfernten TTS-Engine.
---

## features

- **Dialogvertonung:** Unvertonte NPC-Dialoge, Kampfdialoge, Gehilfen und deine eigenen Antwortwahlen werden vorgelesen, jedes einzeln abschaltbar.
- **3D-Chat und Sprechblasen:** Chatnachrichten und NPC-Sprechblasen erklingen im 3D-Raum, du hörst also nur Sprecher in deiner Nähe.
- **Automatisches Weiterschalten:** Der Dialog geht von selbst weiter, wenn die Zeile fertig gesprochen ist, sodass unvertonte Zwischensequenzen wie vertonte laufen.
- **Automatische Stimmenzuordnung:** NPCs bekommen eine Stimme nach Namen, dann nach Volk und Geschlecht, zuletzt die Erzählerstimme.
- **Zwei TTS-Engines:** EchokrauTTS und das ältere AllTalk_TTS laufen auf deinem Rechner, auf einem anderen Rechner oder gar nicht im Modus nur Audiodateien.
- **Native Spieloberfläche:** Jedes Fenster ist ein natives Fenster im FFXIV-Stil, übersetzt auf Englisch, Deutsch, Französisch und Japanisch.

## details

Echokraut ist ein kostenloses, inoffizielles Drittanbieter-Plugin für das Plugin-Framework Dalamud und steht in keiner Verbindung zu Square Enix. Die Sprache kommt von EchokrauTTS, für Echokraut gebaut, im Modus Lokal, Remote oder nur Audiodateien. Bestehende AllTalk_TTS-Einrichtungen laufen weiter; AllTalk wird nur angeboten, solange es deine Engine ist, und der Wechsel zu EchokrauTTS ist endgültig.

Die meisten lokalen Sub-Engines wollen eine Nvidia-GPU unter Windows oder eine AMD-GPU unter Linux mit 6 GB VRAM oder mehr. EchokrauTTS bringt außerdem die CPU-Sub-Engine MOSS mit, die die Grafikkarte dem Spiel überlässt, bei geringerer Audioqualität, und im Remote-Modus erzeugt ein anderer Rechner die Sprache.

Bei der Installation lädt Echokraut ein kuratiertes Paket frei lizenzierter Referenzstimmen. Erzeugte Zeilen kannst du auf der Festplatte zwischenspeichern, über Google Drive teilen und je Charakter im Tab Charaktere des Echokraut-Fensters verwalten, also erneut abspielen, neu erzeugen oder löschen und Stimme, Lautstärke, Volk oder Geschlecht ändern. Der Notensymbol-Knopf in der Dialogleiste öffnet die Seite des Charakters, der gerade spricht.

Während du mit NPCs sprichst, meldet Echokraut die Dialogzeile, ihre Sprache und den sprechenden NPC an eine Community-Datenbank, damit fehlende Zeilen in die Daten des Plugins aufgenommen werden können. Dein Charaktername wird durch einen Platzhalter ersetzt und Chat wird nie gesendet; abschalten kannst du das unter Einstellungen, Speicher und Teilen.

## install

1. Füge diese eigene Quelle zu den experimentellen Plugin-Quellen von Dalamud hinzu:

```
https://raw.githubusercontent.com/RenNagasaki/MyDalamudPlugins/master/pluginmaster.json
```

2. Suche im Dalamud-Plugin-Installer nach Echokraut und installiere es.
3. Folge dem Einrichtungsassistenten: Engine und Modus wählen, dann einrichten und testen.
4. Öffne das Echokraut-Fenster jederzeit mit `/ek` (seine Einstellungen mit `/ekconfig`); deine Charaktere und ihre Sprachclips findest du im Tab Charaktere.

## requirements

- Final Fantasy XIV mit XIVLauncher und Dalamud
- Für lokale Erzeugung: eine Nvidia-GPU unter Windows oder eine AMD-GPU unter Linux, 6 GB VRAM oder mehr empfohlen
- Ohne passende GPU: die CPU-Sub-Engine MOSS oder ein entfernter EchokrauTTS- oder AllTalk_TTS-Server

## faq

### Brauche ich eine Grafikkarte?

Nein. Die CPU-Sub-Engine MOSS von EchokrauTTS läuft ohne, bei geringerer Audioqualität, und im Remote-Modus erzeugt ein Server auf einem anderen Rechner die Sprache.

### Welche Spielsprachen werden unterstützt?

Englische, deutsche, französische und japanische Spielclients.

### Kann ich das Melden der Dialoge abschalten?

Ja, unter Einstellungen, Speicher und Teilen. Dein Charaktername wird nie gesendet und Chat ist nie dabei.
