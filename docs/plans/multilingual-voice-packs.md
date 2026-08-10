# Machbarkeit: Stimmpakete für Deutsch, Französisch und Japanisch

## Status

**Recherche, kein Code.** Erstellt 2026-08-11 auf Wunsch des Users („kannst du gucken, ob du in der
Lage bist, analog zum bisherigen Voicepack Versionen in DE/FR/JA zu finden/erstellen — mit denselben
Kriterien? Das englische hat einen harten Dialekt in Deutsch").

Was am Code/an Datenblättern geprüft ist, steht mit Quelle. Was ich **nicht** verifizieren konnte,
ist als solches markiert.

## Kurzantwort

**Deutsch: ja, gut machbar. Französisch: machbar, aber schwächere Quellenlage. Japanisch: machbar,
aber nur zur Hälfte der Sprecherzahl und unter einer anderen Lizenz.**

⚠ **Wichtiger als die Stimmen: das Plugin kann derzeit gar keine sprachspezifischen Pakete
unterscheiden.** Siehe „Der eigentliche Blocker" — das Beschaffen der Audios ist die leichtere
Hälfte.

## Was „dieselben Kriterien" konkret heißt (aus dem Code gelesen)

Aus `VoicePack/build_adults.py` und `VoicePack/verify_pack.py`:

| Kriterium | Wert |
|---|---|
| Sprecher | **100 je Geschlecht** (`WANT_PER_GENDER = 100`) ⇒ 200 Erwachsene |
| Clips je Stimme | **6** (`CLIPS_PER_VOICE = 6`) |
| Rauschabstand | **≥ 30 dB** (`MIN_SNR_DB = 30.0`) |
| Mindestdauer | **≥ 2,0 s**, Übersteuerung ≤ 0,1 % |
| Ausgabeformat | **24 kHz, mono, PCM 16** + gleichnamige `.txt` mit Transkript |
| Quelle | LibriTTS-R, **CC BY 4.0**, 24 kHz |
| Kinder | 60 Stück, aus **erwachsenen Frauenstimmen** per Pitch-/Formant-Shift erzeugt |

## Befund je Sprache

| Sprache | Bester Kandidat | Lizenz | Rate | Sprecher | Urteil |
|---|---|---|---|---|---|
| **DE** | HUI-Audio-Corpus-German | **CC0** | 44,1 kHz | 122 | **gut** |
| DE (ergänzend) | MLS German | CC BY 4.0 | **16 kHz** | 176 (81m/95w) | Rate zu niedrig |
| DE (auffüllen) | Common Voice de | **CC0** | 48 kHz MP3 | sehr viele | Qualität streut |
| **FR** | MLS French | CC BY 4.0 | **16 kHz** | 142 (62m/80w) | Rate zu niedrig |
| FR (auffüllen) | Common Voice fr | **CC0** | 48 kHz MP3 | viele | Qualität streut |
| **JA** | JVS | **CC BY-SA 4.0** | 24 kHz | **100 gesamt** | Lizenz + Zahl |
| JA (auffüllen) | Common Voice ja | **CC0** | 48 kHz MP3 | deutlich weniger als de/fr | dünn |

### Deutsch — der klare Fall

**HUI-Audio-Corpus-German**: 122 Sprecher, 326 Stunden, **CC0**, **44,1 kHz**, aus LibriVox
aufbereitet, ausdrücklich für TTS gebaut (saubere Audio-Text-Ausrichtung). CC0 ist sogar *freier* als
die heutige CC BY 4.0 — keine Namensnennungspflicht. 44,1 kHz heißt **herunterrechnen** auf 24 kHz,
nicht hochrechnen; das ist der qualitativ richtige Weg.

122 < 200. Aufgefüllt wird aus **Common Voice de** (CC0, sehr groß), wobei der `MIN_SNR_DB = 30`-Filter
die eigentliche Arbeit macht — Common Voice ist Crowd-Material mit stark schwankender Aufnahmequalität.

⚠ **Überschneidungsgefahr**: HUI **und** MLS German stammen beide aus LibriVox. Dieselben Vorleser
können in beiden vorkommen. Falls beide Quellen genutzt werden, muss über den Vorlesernamen
dedupliziert werden — sonst stehen zwei „verschiedene" Stimmen im Paket, die dieselbe Person sind.
Genau diese Falle gab es beim englischen Paket schon einmal in anderer Form (200 Erwachsene waren
bereits vergeben, deshalb blieben für die Kinder nur 58 Sprecher übrig).

### Französisch — machbar, aber ohne Glanzstück

Kein französisches Gegenstück zu HUI gefunden. **MLS French** ist lizenzsauber (CC BY 4.0) und hat
142 Sprecher, liegt aber bei **16 kHz** — für eine Referenzstimme, die geklont wird, ist das ein
echter Nachteil: die fehlenden oberen Frequenzen kommen durch Hochrechnen nicht zurück, und
LibriTTS-R ist ja gerade deshalb 24 kHz.

Realistisch: **Common Voice fr** (CC0, 48 kHz) als Hauptquelle mit strengem Filter, MLS fr als
Ergänzung, wenn 16 kHz akzeptabel ist.

### Japanisch — der Problemfall

**JVS**: 100 Sprecher, 30 Stunden, gezielt für Sprachsynthese gebaut, **kommerzielle Nutzung
ausdrücklich erlaubt**, 24 kHz (48 kHz/24 Bit auf Anfrage für kommerzielle Nutzung). Technisch ideal.

Zwei Haken:

1. ⚠ **Lizenz CC BY-SA 4.0 — „ShareAlike".** Das heutige Paket ist CC BY 4.0. ShareAlike verlangt,
   dass **Bearbeitungen** unter derselben Lizenz weitergegeben werden — und die Kinderstimmen sind
   per Pitch-Shift genau das: Bearbeitungen. Eine bloße Sammlung verschiedener Lizenzen in einem Zip
   ist in der Regel unproblematisch („mere aggregation"), die abgeleiteten Kinderstimmen sind es
   nicht. **Das ist eine Entscheidung, die du treffen musst, keine technische Frage.**
2. **100 Sprecher gesamt**, nicht je Geschlecht — also etwa die Hälfte des Ziels. Common Voice ja ist
   deutlich kleiner als de/fr und füllt die Lücke nur teilweise.

## ⚠ Der eigentliche Blocker: das Plugin kennt keine Sprache bei Stimmen

Am Code geprüft — und das ist der Grund, warum die Beschaffung die leichtere Hälfte ist:

- **`EchokrautVoice` hat kein Sprachfeld.** Es gibt `IsAdultVoice`, `IsChildVoice`, `IsElderVoice`,
  `UseAsRandom`, erlaubte Rassen und Geschlechter — **keine Sprache**.
- **Die Dateinamen-Grammatik hat keine Sprachkomponente**: `Gender_RacePool[-BodyType]_NPCnnn.wav`.
  `BackendService.MapVoices` leitet daraus Geschlecht, Rassen und Alter ab, sonst nichts.
- **`voicePackUrl` in `RemoteUrls.json` ist EIN String**, kein Wörterbuch.

⇒ Vier Sprachpakete lassen sich heute weder herunterladen noch auseinanderhalten. Vorhandenes
Vorbild direkt daneben: **`voiceNameUrls` ist bereits ein Wörterbuch je Sprache** — dieselbe Form auf
`voicePackUrl` anzuwenden, ist der naheliegende Weg.

Zu klären ist außerdem, was beim Sprachwechsel passieren soll: Der lokale EchokrauTTS-Wrapper **lädt
ein Modell je Lauf** und lehnt eine abweichende Sprache je Anfrage ab (deshalb wird `language` im
`/tts` bewusst weggelassen, `EchokrauTtsBackend.cs:29-30,133`). AllTalk dagegen bekommt die Sprache
je Anfrage mit (`AlltalkBackend.cs:57`). Ein sprachspezifisches Paket muss also mindestens zum
Client-Sprachstand passen — und die NPC-Stimmzuordnungen hängen an Dateinamen, die sich beim Wechsel
ändern würden.

## Kinderstimmen: kein neues Beschaffungsproblem

Die 60 Kinderstimmen wurden nicht gefunden, sondern **erzeugt** — aus erwachsenen Frauenstimmen per
Praat `Change gender...` (Formant-Ratio + Ziel-Pitch + Range-Faktor). Dasselbe Verfahren funktioniert
unverändert auf deutschen, französischen und japanischen Frauenstimmen und **erbt deren Akzent
automatisch**. Für die Kinder muss also nichts zusätzlich beschafft werden — `build_children.py` und
`score_children.py` sind wiederverwendbar, nur die Quellenliste wechselt.

## Empfohlener Weg

1. **Deutsch zuerst** — beste Quellenlage, und es ist die Sprache, deren Akzentproblem gemeldet wurde.
   HUI (CC0, 44,1 kHz) als Kern, Auffüllung aus Common Voice de, Dedup gegen LibriVox-Doppelgänger.
2. **Vorher oder parallel: die Sprachdimension im Plugin.** Ohne sie ist ein deutsches Paket nicht
   ausspielbar. Das ist der kritische Pfad, nicht das Audio.
3. **Französisch danach**, Common-Voice-getrieben.
4. **Japanisch zuletzt** und erst nach deiner Lizenzentscheidung zu CC BY-SA.

Grobe Schätzung, sobald die Quellen feststehen: **je Sprache 1–2 Tage** Bauzeit (die Pipeline
existiert), plus **1–2 Tage** für die Sprachdimension im Plugin.

## Was ich NICHT verifiziert habe

- **Genaue Sprecherzahlen und Stundenzahlen von Common Voice je Sprache** — die Übersichtsseite gab
  sie nicht her. Dass de/fr groß und ja deutlich kleiner ist, ist eine begründete Annahme, keine
  Messung.
- **Geschlechterverteilung in JVS** (grob hälftig erwartet) und in HUI.
- **Wie viele Sprecher den `SNR ≥ 30 dB`-Filter je Quelle überstehen.** Beim englischen Paket war
  genau das die Engstelle — bei Common Voice erwarte ich eine deutlich höhere Ausfallrate als bei
  LibriTTS-R. **Das ist die Zahl, die über Machbarkeit entscheidet, und sie lässt sich nur durch
  einen Probelauf ermitteln.**
- Ob HUI und MLS German tatsächlich Sprecher teilen (nur als Risiko hergeleitet, nicht geprüft).

## Offene Fragen an dich

1. **CC BY-SA für Japanisch akzeptabel?** Wenn nein, fällt JVS weg und Japanisch wird deutlich
   dünner.
2. **Ein Paket je Sprache oder ein großes gemischtes?** Getrennt ist kleiner im Download und
   erlaubt, nur die eigene Sprache zu ziehen — verlangt aber die Sprachdimension im Plugin.
3. **Sollen die deutschen Stimmen die englischen ersetzen oder ergänzen?** Ersetzen ändert bei
   bestehenden Nutzern die Stimmen aller NPCs; ergänzen verdoppelt die Auswahl und braucht eine
   Filterregel.
4. **Ist 24 kHz zu halten?** Falls ja, scheiden MLS de/fr als Hauptquelle aus (16 kHz).

## Quellen

- MLS: <https://www.openslr.org/94/> · <https://arxiv.org/abs/2012.03411>
- HUI-Audio-Corpus-German: <https://arxiv.org/abs/2106.06309> · <https://github.com/iisys-hof/HUI-Audio-Corpus-German>
- JVS: <https://arxiv.org/abs/1908.06248> · <https://sites.google.com/site/shinnosuketakamichi/research-topics/jvs_corpus>
- Common Voice: <https://commonvoice.mozilla.org/en/datasets>
