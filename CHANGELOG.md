# Änderungen

Neue Einträge immer oben einfügen. Der Abschnitt mit der passenden Versionsnummer wird beim Release
automatisch als Beschreibung übernommen und in der App beim Update angezeigt.

## 27.1.3
- **Alle Sounds ausgetauscht**: echte, aufeinander abgestimmte Sounds statt künstlicher Pling-Töne – für Clip, Hotkey, Screenshot, Aufnahme, Fehler, Startanimation und alle Klicks. 21 Sounds zur Auswahl unter Sound & Hinweise (oder weiter eine eigene Datei). Deine bisherige Auswahl wird automatisch auf den passenden neuen Sound umgestellt.
- **Info-Symbole in den Einstellungen**: Hinter Überschriften, Feldern und Schaltern sitzt jetzt ein kleines „i“. Maus drüber oder Klick zeigt sofort, was man dort einstellt.
- **Seitenleiste**: Knöpfe „Pausieren“, „Bibliothek“ und „Optionen“ haben jetzt saubere runde Ecken statt eckiger dunkler Kästen.
- **Discord-Status entfernt** (samt App-ID-Feld). „Für Discord“ zum Verkleinern von Clips bleibt.
- **Neue Standard-Einstellungen für Neuinstallationen**: startet mit Windows im Infobereich, Tray-Klick und erneuter Start öffnen das Hauptfenster, Tasten Alt+F5 (Clip), Alt+F6 (Aufnahme), Alt+F7 (Screenshot), Farben Violett und Cyan. Bestehende Einstellungen bleiben, wie sie sind.
- **Fehler behoben**: „Standardfarben“ setzte noch die alten Farben Grün und Blau.

## 27.1.2
- **Discord-Status ist jetzt fest eingebaut**: Läuft Discord, steht bei deinem Profil automatisch z.B. **„Clipt Minecraft · mit ReplayClip“** – keine App-ID mehr nötig. Abschalten unter Einstellungen › Allgemein › „Discord-Status anzeigen“.

## 27.1.1
- **Seitenleiste jetzt links** (wie bei NVIDIA) und **ohne Ruckeln**: Das Fenster selbst bewegt sich nicht mehr – eingeschoben wird nur ein Bild davon. Dadurch blitzt beim Öffnen nichts mehr auf dem Zweitmonitor auf, und die „Geister“-Bilder beim Ein-/Ausblenden sind weg (Windows' eigene Fenster-Animation ist für Seitenleiste, Startanimation, Einblendung und Mini-Anzeige aus).
- **Bibliothek scrollt flüssiger**:
  - Vorschaubilder werden im Hintergrund geladen statt beim Zeichnen – vorher hat jedes neu ins Bild gescrollte Vorschaubild (bei Screenshots sogar das ganze Bild) kurz alles angehalten.
  - Ruhige Kacheln werden einmal fertig gezeichnet und beim Scrollen nur noch kopiert; Vorschaubilder knapp außerhalb des Sichtbereichs werden vorgeladen.
  - Touchpads und Free-Spin-Mausräder scrollen jetzt anteilig statt in großen Sprüngen.
  - Während des Scrollens leuchtet keine Kachel mehr auf, die längst weggescrollt ist.
- **Einstellungen aufgeräumt**: Lange Erklärtexte sind in die Hinweise beim Drüberfahren gewandert, Schalter haben kurze Namen. Wo es noch etwas zu wissen gibt, steht eine kurze graue Zeile mit „…“ – Maus drüber zeigt die Details.
- **Fehler behoben**:
  - „Für Discord“ mischte bei den Standard-Spuren alle Spuren zusammen – Discord, Spotify und Spiel waren dann doppelt und zu laut drin. Jetzt: Gesamt + Mikrofon (oder die Mix-Spur).
  - Umbenennen eines Screenshots machte daraus eine .mp4-Datei.
  - Ein gesperrter Unterordner (z.B. „System Volume Information“, wenn der Speicherort ein ganzes Laufwerk ist) ließ die ganze Bibliothek leer erscheinen.
  - Schlug der Grafikkarten-Test einmal fehl (z.B. direkt nach dem Aufwachen aus dem Standby), blieb ReplayClip bis zum Neustart auf dem Prozessor-Encoder. Jetzt wird nach einer Minute neu geprüft.
  - Sortierung „Spiel/App“ wurde beim nächsten Start auf „Dauer“ zurückgesetzt.
  - Einstellungen werden atomar gespeichert (bei einem Absturz genau beim Speichern gingen sie sonst verloren).
  - Update: Eine noch gesperrte alte Programmdatei verhindert das Update nicht mehr.
  - Kleinere Speicherlecks (Vorschaubilder in Hinweisen, Kontextmenüs, Prozess-Objekte) beseitigt.
- **Weniger Last im Hintergrund**: Kopfzeile wird bei geschlossenem Fenster nicht mehr aktualisiert, der feine Windows-Timer läuft nur noch während Animationen, die Kopfzeile zeichnet ohne Bewegung nur noch 30 statt 60 Bilder/s.
- Aufgeräumt: ungenutzter Code und eine wirkungslose Einstellung entfernt, Versionsanzeige immer dreistellig (27.1.1), Beschreibungen und Liesmich auf den aktuellen Stand gebracht.

## 27.1.0
- **Discord-Status** wie bei Medal: bei deinem Discord-Profil steht z.B. **„Clipt Minecraft · mit ReplayClip“** (mit Logo, Laufzeit und Knopf „ReplayClip holen“), bei Dauer-Aufnahme „Nimmt Minecraft auf“. Erkennt Spiele im Vollbild/randlos sowie die Programme aus „Rewind nur, wenn …“; Browser, Launcher & Co. werden ignoriert. An/aus unter Allgemein. Braucht eine Discord-App-ID (Allgemein › Discord-App-ID).
- **RAM im Hintergrund**: Läuft ReplayClip nur im Tray, wird jetzt von selbst aufgeräumt (kurz nach dem Start und regelmäßig) – vorher erst nach einmal Öffnen und Schließen. Liegt der Rewind-Puffer im RAM, bleibt er bewusst im Arbeitsspeicher (vorher wurde er beim „Aufräumen“ in die Auslagerungsdatei geschoben – also doch auf die SSD geschrieben).
- Enthält alles aus 26.12.5:
- **Neue Seitenleiste** (wie früher das NVIDIA-Overlay): **Alt+Z** schiebt am Bildschirmrand eine schlanke Leiste rein – Status (Rewind/Puffer/RAM), große Knöpfe für **Clip speichern**, **Aufnahme** und **Screenshot**, Rewind pausieren, und die **8 neuesten Clips** mit Vorschaubild (Klick = öffnen/schneiden, Rechtsklick = abspielen/im Explorer). Schließt bei Klick daneben oder Esc. Tastenkürzel änderbar unter Tastenkürzel › Seitenleiste.
- **Spart RAM**: Ein Klick aufs Tray-Symbol und ein erneuter Start über Startmenü/Windows-Suche öffnen jetzt die Seitenleiste statt des großen Fensters (einstellbar unter Allgemein). Startet ReplayClip im Hintergrund, wird die Bibliothek erst geladen, wenn du das Hauptfenster wirklich öffnest. Doppelklick aufs Tray-Symbol öffnet weiterhin das Hauptfenster.
- **Startanimation flüssig**: läuft jetzt in einem eigenen Fenster und eigenem Thread mit Bildschirm-Takt – sie ruckelt nicht mehr, während das Hauptfenster nebenbei lädt, und blendet weich aus statt das ganze Fenster nach oben zu schieben.

## 26.12.4
- **Neustart nach Update klappt immer**: Brauchte die alte Version zum Beenden länger als 10 s (z.B. AMD-Grafik-/Audiotreiber, die beim Stoppen hängen), gab die neue Version auf und es lief gar nichts mehr. Jetzt wartet sie etwas länger und beendet die alte Instanz notfalls selbst.
- Beenden geht schneller: Rewind/Audio bekommt höchstens 4 s, danach wird trotzdem beendet (FFmpeg wird ohnehin automatisch mit geschlossen).
- Log: Neustart-Probleme und ein zweiter Start werden protokolliert.

## 26.12.3
- **RAM-Verbrauch sichtbar**: Liegt der Puffer im Arbeitsspeicher, zeigt die Kopfzeile ihn direkt an („Puffer 1:23 / 2:00 · RAM 0,8 GB · …“).
- **Cliplänge wird wieder sauber begrenzt**: Der Puffer zählt jetzt nach Uhrzeit statt nach Stücken. Liefert der Encoder weniger Bilder als eingestellt (z.B. unter Last), wurden die Stücke länger und Clips damit länger als die Pufferlänge – jetzt nicht mehr (RAM und Platte). Außerdem wurde der RAM-Puffer nach einem Speicherversuch auf leeren Puffer nicht mehr gekürzt – behoben.
- Log: echte Windows-Version, normales Stoppen nicht mehr als Warnung.

## 26.12.2
- **Neue Standard-Tonspuren**: 1 Gesamter PC-Sound · 2 Discord · 3 Mikrofon (mit Rauschunterdrückung) · 4 Spotify · 5 Restlicher PC-Sound (meist das Spiel). Spur 1 ist das, was jeder Player abspielt; im Schnittprogramm lassen sich Discord, Mikro, Musik und Spiel einzeln regeln.
- Bestehende Einstellungen bleiben – unter Audiospuren gibt es neben den Pfeilen einen Knopf „Standard-Spuren“, der diese Aufteilung übernimmt.
- Editor: Eine „Gesamt“-Spur ist (wie „Mix“) anfangs stumm, wenn es Einzelspuren gibt – sonst wäre alles doppelt laut.

## 26.12.1
**Neues Versionsschema:** Jahr.Monat.Nummer – 26.12.1 ist das erste Release im Dezember 2026. Updates von 2.x kommen ganz normal an.

- **Pegelanzeige ruhig statt zappelig**: VU-artige Glättung (schnell hoch, sanft runter), Spitzenmarke bleibt kurz stehen und sinkt dann langsam.
- **Einblendung unten rechts verschwindet wieder zuverlässig**: Maus drauf hält sie nur an (max. 6 s), Drüberwischen setzt den Timer nicht mehr zurück.
- **Schnellere, flüssigere Oberfläche**:
  - Kopfzeile zeichnet in ruhigen Momenten nur noch die Pegel bzw. den blinkenden Status neu statt der ganzen Leiste; Hintergrund-Verlauf wird zwischengespeichert.
  - Kein ständiges Neuzeichnen mehr, wenn Rewind aus ist.
  - Textmaße und Schriften werden zwischengespeichert (vorher bei jedem Bild neu berechnet).
  - Zurückwechseln ins Fenster baut die Bibliothek nur noch neu auf, wenn sich auf der Platte etwas geändert hat – kein Flackern, keine erneute Einflug-Animation.
  - Knöpfe oben werden nicht mehr zweimal pro Sekunde neu ausgerichtet.

## 2.5.2
- **Mini-Anzeige im Spiel** (Sound & Hinweise › Einblendungen, an/aus): kleine Pille in einer wählbaren Ecke – „REWIND“, „SPEICHERT …“ oder „REC 12:34“. Klickt durch, stiehlt keinen Fokus. Sichtbar im randlosen Fenstermodus (nicht bei exklusivem Vollbild).
- **Mehr Sound in der Oberfläche**: dezente Klicks beim Navigieren, Umschalten Rewind/Aufnahme, Schaltern (an/aus klingen verschieden), Knöpfen, Öffnen/Schließen von Einstellungen und Editor, Löschen – plus ein Start-Sound zur Animation. Abschaltbar und in 4 Lautstärken (Sound & Hinweise). Clip-Sounds werden nie davon unterbrochen.
- **Startanimation auch beim erneuten Öffnen** über die Windows-Suche, das Startmenü oder eine Verknüpfung (wenn ReplayClip schon im Hintergrund lief). An/aus unter Allgemein.
- **Spiele & Apps löschen**: Rechtsklick auf den Ordner › Löschen … – alle Ordner dieses Spiels (auch in Monats- und weiteren Bibliotheks-Ordnern) wandern mit Inhalt in den Papierkorb, vorher Abfrage mit Anzahl und Größe.

## 2.5.1
- **Schließen ohne Windows-Benachrichtigung**: Beim Schließen des Fensters erscheint jetzt eine kleine Einblendung in der Ecke („ReplayClip läuft im Hintergrund“ + Tastenkürzel) – gleiche Ecke wie die Clip-Einblendung. Einstellbar unter Allgemein › Fenster schließen (Einblendung / Windows-Benachrichtigung / kein Hinweis).
- **Startanimation** beim ersten Öffnen des Fensters: Logo-Ring zieht sich auf, Aufnahme-Punkt springt auf, dann gleitet alles nach oben weg (~1 s, Klick überspringt). Abschaltbar unter Allgemein; bei „Animationen aus“ automatisch aus.
- **Erklärungen beim Überfahren** in den Einstellungen: Maus auf eine Beschriftung, ein Feld oder einen Schalter zeigt, was die Option macht und wann sie sinnvoll ist.

## 2.5.0
- **Tags, Favoriten und Schnitte gehen nicht mehr verloren** (auch nicht beim Update): Die Infos werden jetzt doppelt gespeichert – in `%LOCALAPPDATA%\ReplayClip\bibliothek.txt` **und** versteckt direkt in jedem Bibliotheks-Ordner (`.replayclip-bibliothek.txt`, bleibt bei den Videos – auch nach Neuinstallation oder anderem Laufwerksbuchstaben). Laden mit mehreren Versuchen und Rückfall auf Sicherungen; solange nicht sicher geladen wurde, wird nie gespeichert. Dazu `.bak` und tägliche Sicherungen unter `Sicherungen\`. Einträge von gerade nicht erreichbaren Laufwerken bleiben erhalten.
- **Rewind nach Sperren/Standby sofort wieder da**: ReplayClip merkt Entsperren und Aufwachen und startet die Erfassung direkt neu – kein Warten mehr bis zu 5 Minuten. Ein **Wächter** prüft jede Sekunde, ob wirklich Bilder ankommen; hängt FFmpeg (oder bricht eine Tonleitung ab – „Pipe geschlossen“), wird automatisch neu gestartet.
- **Puffer im Arbeitsspeicher – schont die SSD**: Der Rewind-Puffer liegt jetzt (wenn genug RAM frei ist) im RAM statt als Dauer-Schreiblast auf der Platte. Einstellbar unter Video & Rewind › Puffer-Ort. Clips sind damit auch sofort gespeichert (kein Warten aufs letzte Stück).
- **Rewind nur, wenn ein Programm läuft** (z.B. Discord oder ein Spiel): startet automatisch, stoppt 30 s nachdem alle zu sind. Video & Rewind › „Rewind nur, wenn eines dieser Programme läuft“.
- **Spiele & Apps umbenennen**: Rechtsklick auf den Ordner › Umbenennen. Ordner auf der Platte (auch in Monatsordnern und allen Bibliotheks-Ordnern) werden umbenannt bzw. zusammengeführt, Tags/Favoriten/Farbe wandern mit. Dazu „Ordner öffnen“.
- **Protokoll (Log)**: Alles, was ReplayClip tut, steht in `%LOCALAPPDATA%\ReplayClip\Logs\replayclip.log` (Starts, Neustarts mit Grund, FFmpeg-Meldungen, gespeicherte Clips, Updates, Fehler). Öffnen unter Einstellungen › Über › Protokoll; die Diagnose enthält die letzten Log-Zeilen.

## 2.4.1
- Kein „FFmpeg-Fehler … Generic error in an external library“ mehr als Abbruch: Wenn Windows die Bildschirm-Erfassung kurz wegnimmt (Sperrbildschirm, UAC-Abfrage, exklusives Vollbild, Auflösungs-/HDR-Wechsel, Monitor aus), startet Rewind bzw. die Aufnahme jetzt still und dauerhaft neu – erst sofort, dann mit wachsender Pause (max. 30 s). Oben steht solange „Bildschirm-Erfassung unterbrochen – starte neu …“. Eine laufende Aufnahme wird gesichert und als neuer Teil fortgesetzt.

## 2.4.0
- **Spiele & Apps = echte Ordner**: mit „+“ neuen Ordner anlegen (im Speicherort oder – falls eingerichtet – in einem weiteren Bibliotheks-Ordner). Leere Ordner erscheinen auch in der Liste.
- **Clips verschieben wie im Explorer**: Clips aus der Ansicht links auf einen Spiel-Ordner ziehen – Datei wird verschoben, Tags und Favoriten bleiben erhalten.
- Ordnerfarbe: Klick auf den Farbpunkt (wie bei Tags).
- **Technische Infos** rechts im Detailbereich: Auflösung, Bildrate, Codec, Bitrate und Tonspuren (bei Screenshots Bildgröße und Format).

## 2.3.1
- Löschen in der Bibliothek klappt jetzt auch direkt nach dem Ansehen/Überfahren: Hover-Vorschau und alle FFmpeg-Prozesse, die die Datei offen halten, werden vorher beendet; falls Windows die Datei noch kurz sperrt, wird automatisch erneut versucht.

## 2.3.0
- **Zielordner beim Schneiden wählbar**: neben dem Original, ein Spiel-Ordner aus der Bibliothek oder ein beliebiger Ordner.
- **Editor-Tasten frei belegbar** (Einstellungen › Tastenkürzel › Im Editor). Neu: **Esc** = zurück zur Bibliothek, **Entf** = Clip/Screenshot löschen, **Strg+S** = speichern.
- **Kein Übersteuern mehr in der Vorschau**: eine vorhandene „Mix“-Spur ist anfangs stumm (sonst wäre alles doppelt laut), die Summe hat einen Begrenzer.
- **Editor aufgeräumt**: Speichern-Leiste ist jetzt eine schmale Zeile, Ton- und Bild-Optionen klappen unter „Ton & Bild“ auf – mehr Platz für Video und Spuren.
- **FFmpeg bleibt nach dem Schneiden nicht mehr hängen**: Beim Speichern/Schließen werden alle Vorschau-Prozesse der Datei beendet, das Original lässt sich danach sofort löschen.

## 2.2.6
- Absturz beim Öffnen der Einstellungen behoben („Index lag außerhalb des Bereichs“): Die Größenanzeige beim Speicherlimit wurde manchmal aus einem Hintergrund-Thread gesetzt, bevor das Fenster fertig war. Solche Aufrufe werden jetzt sicher bis zum Fensterstart zurückgehalten (auch im Hauptfenster).

## 2.2.5
- **Speicherlimit für Clips** (Einstellungen › Bibliothek): ab X GB werden die ältesten Clips automatisch gelöscht – Favoriten und getaggte Clips auf Wunsch geschützt.
- **Löschen direkt im Editor** – für Clips und Screenshots (in den Papierkorb).
- **Tastenkürzel entfernen**: Esc/Entf im Feld oder neuer ✕-Knopf daneben.
- Hinweis-Leiste (z.B. „Tastenkürzel bereits belegt“) lässt sich mit ✕ wegklicken.

## 2.2.0
- **Sounds für jedes Ereignis**: Clip gespeichert, Hotkey gedrückt, Screenshot, Aufnahme startet, Aufnahme gespeichert – jeweils aus der Liste oder eigene Datei (Einstellungen › Sound & Hinweise).
- **9 neue Sounds**: Erfolg, Glitzer, Level-Up, Blip, Wassertropfen, Whoosh, Laser, Kamera (mechanisch), Tiefer Ton.
- **Weitere Bibliotheks-Ordner** (Einstellungen › Bibliothek): zusätzliche Ordner, z.B. eine zweite Platte, werden mit dem Speicherort zu einem Pool zusammengeführt.
- Screenshots zeigen beim Überfahren keinen Play-Knopf mehr.
- Kopfleiste überlappt nicht mehr bei schmalem Fenster: erst verschwinden die Kürzel, dann wird „Screenshot“ zum Symbol, Pegel und Status weichen aus.
- Kopfleiste: Kürzel-Anzeige in den Knöpfen jetzt als Pille, gleichmäßige Abstände, alle Knöpfe gleich hoch; Layout springt nicht mehr, wenn sich der Knopftext ändert.

## 2.1.1
- Kopfleiste: Versions-Chip sauber auf Höhe des Titels (Pille mit Farbverlauf-Rand).
- Knöpfe „Clip speichern“, „Screenshot“ und Einstellungen jetzt rund wie der Rewind/Aufnahme-Umschalter.
- Neues App-Icon und Tray-Symbol im 2.x-Design (Violett/Pink).

## 2.1.0
- Umschalter oben nur noch **Rewind ↔ Aufnahme**; **Screenshot** ist ein eigener Knopf daneben (geht immer, auch Alt+F12).
- Bibliothek links: **Clips / Aufnahmen / Screenshots** direkt wählbar.
- **Farben direkt in der Bibliothek**: Klick auf den Farbpunkt eines Tags oder Spiels = Farbe ändern (Rechtsklick geht auch).
- **„+“ bei Tags**: neuen Tag anlegen (wird Schnell-Tag und – wenn Clips ausgewählt sind – gleich vergeben). Schnell-Tags stehen immer in der Liste.
- **Einstellungen aufgeräumt**: Gruppen (Aufnahme / Bibliothek / Programm) und **Suchfeld**, das alle Texte aller Seiten durchsucht.
- **Kurzanleitung beim ersten Start** (überspringbar, später unter Einstellungen › Über erneut aufrufbar).
- Stabile Version (keine Beta mehr).

## 2.0.0
**2.0 Beta – neues Design (Violett/Pink) und drei Modi oben in der Leiste:**
- **Rewind**: der bekannte Replay-Puffer – läuft jetzt immer, Clip speichern mit Alt+F10. Der Knopf „Buffer starten/stoppen“ entfällt; pausieren geht unter Einstellungen › Aufnahme › Rewind (oder im Tray-Menü).
- **Aufnahme**: dauerhafte Aufnahme ohne Zeitlimit, z.B. für Turniere. Start/Stopp oben oder mit Alt+F9. Eigener Speicherort, Ordnerstruktur und Mindest-Speicherplatz (stoppt automatisch, bevor die Platte voll ist). Absturzsicher (MKV → MP4), bei Abbruch geht es als neuer Teil weiter.
- **Screenshot**: Alt+F12 (in jedem Modus) – eigener Speicherort, Ordner ungeordnet / nach Spiel / Spiel + Monat / Monat + Spiel / Datum, PNG oder JPG, auf Wunsch in die Zwischenablage. Bild-Editor: zuschneiden, Größe ändern, drehen, Format wählen.
- Die Bibliothek zeigt je nach Modus Clips, Aufnahmen oder Screenshots.

## 1.6.0
- **Für Discord**: Clip mit einem Klick unter Discords Upload-Grenze rechnen (10 / 50 / 500 MB einstellbar) – landet direkt in der Zwischenablage, in Discord Strg+V.
- **Hover-Vorschau** in der Bibliothek: Maus über eine Kachel halten und links/rechts bewegen = durch den Clip spulen.
- **Mehrere Abschnitte schneiden**: im Editor Auswahl setzen und **A** drücken (oder „+ Abschnitt“) – alle Abschnitte werden beim Speichern aneinandergehängt.
- **Controller-Hotkey**: Clip speichern per Tastenkombination am Controller (Einstellungen › Tastenkürzel).
- **Rauschunterdrückung** je Tonspur (filtert Tastatur, Lüfter, Rauschen – ideal fürs Mikro).
- Weniger RAM und CPU: Im Infobereich werden Vorschaubilder freigegeben und der Arbeitsspeicher an Windows zurückgegeben; die Kopfleiste zeichnet nicht mehr, solange das Fenster versteckt ist; kleinere Bild-Caches.

## 1.5.1
- Läuft jetzt auch mit **AMD-Grafikkarten** (AMF), **Intel-/Onboard-Grafik** (Quick Sync) und **ganz ohne Grafikkarte** (Prozessor, x264).
  Einstellungen › Aufnahme › Encoder: „Automatisch erkennen“ testet, was auf dem PC funktioniert, und zeigt das Ergebnis an.
- Editor-Export nutzt ebenfalls den passenden Encoder (mit Prozessor als Rückfallebene).
- Eigene Einstellungsseite **Updates**: installierte Version, letzte Suche, Neuerungen der neuen Version und „Jetzt aktualisieren“.
- **Mitteilung bei neuer Version**: Hinweis im Fenster und Windows-Mitteilung, wenn ReplayClip im Hintergrund läuft.

## 1.5.0
- Updates direkt in der App: ReplayClip prüft GitHub auf neue Versionen, zeigt die Neuerungen und aktualisiert sich auf Wunsch selbst (Einstellungen › Allgemein › Updates).
- Projekt auf GitHub: automatischer Build und Release, sobald eine neue Versionsnummer hochgeladen wird.

## 1.4.9
- Kopfleiste (Pufferbalken, Timer, Pegel) läuft beim Hovern in der Bibliothek flüssig weiter.

## 1.4.8
- Tag-Farben selbst wählen (Rechtsklick auf einen Tag).
- Tastenkürzel „Buffer an/aus“ entfernt.
- Version steht im Namen der Zip-Datei.

## 1.4.5
- Pegel und Statuszeile werden auch während Animationen aktualisiert.

## 1.4.4
- FFmpeg wird zusammen mit ReplayClip beendet (auch bei „Task beenden“).
- „ReplayClip starten.bat“ beendet alte Versionen und öffnet das Fenster direkt.

## 1.4.3
- Lautstärke je Spur bis 500 % mit weichem Begrenzer.
- Tiefer Ton beim Drücken des Hotkeys, höherer Ton wenn der Clip gespeichert ist.
- Editor schließt beim Speichern sofort, gerendert wird im Hintergrund mit Fortschritt auf der Kachel.

## 1.4.2
- Deutlich flüssigeres Hovern in der Bibliothek (an die Bildwiederholrate gekoppelt, nur betroffene Kacheln neu zeichnen).

## 1.4.1
- „Spur bearbeiten“ in den Einstellungen repariert.

## 1.4
- Neues Design mit Schrift Inter, eigene Primär-/Sekundärfarbe, Animationen.
- Sound bei „Clip gespeichert“ wählbar (eingebaut oder eigene Datei), Einblendung über dem Spiel.
- Puffer wird nach dem Speichern geleert (abschaltbar).
- Flüssigerer Editor.

## Frühere Versionen (bis 1.3)
- Replay-Buffer mit NVENC, getrennte Tonspuren (z.B. Discord / PC / Mikrofon), Hotkey.
- Pegelanzeige und Test je Tonspur.
- Schnitt-Editor: kürzen, Spuren stummschalten, Lautstärke, Export als Mix und/oder einzelne Spuren.
- Dunkle Oberfläche, Bibliothek mit Ordnern je Spiel, Tags, Schnell-Tags 1–9, Favoriten.
