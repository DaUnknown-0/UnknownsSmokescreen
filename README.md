# Unknown's Smokescreen

Lokaler Stream-Schutz für [The Other Roles](https://github.com/TheOtherRolesAU/TheOtherRoles). Die Mod öffnet ein zweites Fenster, das **Stream-Fenster**. Es zeigt dein Spiel in einer öffentlichen Fassung, in der du immer ein gewöhnlicher **Crewmate** bist. Du nimmst in OBS dieses Fenster auf statt des Spiels. Dein Spielfenster bleibt unverändert: Dort siehst du deine echte Rolle, alle Knöpfe und alle Hinweise wie immer.

Diese Mod steht in keiner Verbindung zu Innersloth LLC. Among Us und zugehörige Materialien gehören Innersloth LLC.

> Seit 1.0.1 gilt die neue Bauweise auch im Full Release. Bis 1.0.0 zeigte das Spielfenster die Crew-Fassung und ein aufnahmegeschütztes Overlay die echte Rolle. Das hing am Aufnahmeschutz von Windows und an der Aufnahmeart in OBS. Jetzt ist es umgekehrt: Das Spiel bleibt, wie es ist, und der Stream bekommt ein eigenes Bild.

## Einrichten

1. `UnknownsSmokescreen.dll` nach `BepInEx/plugins` legen. TOR und BepInEx/Il2Cpp müssen installiert sein.
2. Im Spiel den Streamer-Modus einschalten (Standard) oder im Menü **Activation** auf `Always` stellen.
3. OBS öffnen, im Spiel **F3** drücken und auf **Add to OBS** klicken. Beim allerersten Mal nennt das Menü einen Schritt in OBS: **Werkzeuge > WebSocket-Servereinstellungen**, Haken bei **WebSocket-Server aktivieren**, **OK**. Den Rest macht die Mod von selbst.
4. Vor dem ersten Stream eine kurze lokale Aufnahme machen und ansehen.

### Was "Add to OBS" macht

- Legt in der aktuellen OBS-Szene die Quelle "Smokescreen Stream" an. Ein zweiter Klick legt keine zweite an, sondern prüft und berichtigt die vorhandene.
- Zeigt die Szene schon das echte Spiel (Spiel- oder Fensteraufnahme von Among Us, Aufnahme beliebiger Vollbildprogramme), bekommt die neue Quelle dessen Platz, Größe und Ebene. Kamera, Chat und Alerts bleiben davor. Die alte Quelle wird **ausgeblendet, nicht gelöscht**. Hatte sie den Spielton, übernimmt ihn die neue.
- Sonst füllt sie die ganze Leinwand, über dem Hintergrund und unter dem Rest.
- Füllt die Quelle die Szene nicht, sagt das Menü es und zeigt den Knopf **Make it fill the whole scene**. Von selbst ändert die Mod die Größe einer vorhandenen Quelle nicht, sie kann ja Absicht sein.
- Warnt, wenn eine Bildschirmaufnahme sichtbar ist oder andere Szenen noch das echte Spiel zeigen.

Die Mod spricht dafür mit der WebSocket-Schnittstelle, die OBS seit Version 28 mitbringt, nur auf diesem Rechner (127.0.0.1) und nur nach dem Klick. Port und Passwort liest sie aus den Einstellungen von OBS, speichert sie nicht und schreibt sie in kein Log.

### Von Hand

In OBS eine **Fensteraufnahme** anlegen, das Fenster **"Smokescreen Stream"** wählen und bei **Übereinstimmungspriorität** **"Fenstertitel muss übereinstimmen"** einstellen. Das Spielfenster selbst gehört nicht in die Szene.

> **Wichtig:** Nie "…, sonst Fenster desselben Programms finden" wählen. Spiel und Stream-Fenster gehören beide zu `Among Us.exe`. Ist das Stream-Fenster gerade zu, etwa weil der Streamer-Modus aus ist, nimmt OBS mit dieser Einstellung das echte Spiel auf.

Das Stream-Fenster liegt genau hinter dem Spiel und hat immer dieselbe Auflösung wie das Spielbild (siehe Kosten und Ausfallwege). Es folgt dem Spiel, wenn du es verschiebst, auf einen anderen Bildschirm ziehst oder die Auflösung wechselst. Die Aufnahme ist immer vollständig, auch wenn das Stream-Fenster zum Teil oder ganz außerhalb des Bildschirms liegt.

Der Knopf **Show stream window** im Menü holt es für fünf Sekunden nach vorn. Es hat keinen Rahmen, lässt sich aber überall anfassen und an einen anderen Platz ziehen, etwa auf den zweiten Bildschirm. Dort bleibt es bis zum nächsten Druck auf den Knopf oder bis zum Neustart.

## Was die Zuschauer sehen

- **Namen:** alle weiß, ohne Herz der Lovers, ohne (G), (M), (J) der Mafia, ohne § und $. Der Zusatz (L) oder (D) im Meeting bleibt, den sieht jeder.
- **Rolle:** über dem eigenen Kopf, im Meeting und im Intro steht "Crewmate" in der Farbe der Crew.
- **Taskliste:** beginnt mit "Crewmate: Find the Impostors". Zeilen für Rolle, Modifier und Lovers fehlen, und der Kasten hat die Größe der öffentlichen Liste.
- **Knöpfe:** nur Use, Report und Pet, dazu der Garlic-Knopf, den bei aktivem Knoblauch jeder hat. Kill, Vent, Sabotage und alle Rollenknöpfe fehlen samt Abklingzeit und Ladungen.
- **Karte:** blau wie bei der Crew, ohne Sabotage-Knöpfe. Eine Admin-Karte, die eine Rolle von unterwegs öffnet, fehlt ganz. An der Admin-Konsole bleibt sie, außer während des Hacks des Hackers (farbige Symbole).
- **Meeting:** keine Guesser-Ziele, keine Swapper-Kästchen, anonyme Stimmen grau.
- **Chat:** nur Nachrichten, die alle Spieler bekommen. Rollenmeldungen und Teamchats fehlen. Außerhalb des Meetings fehlt der Chat-Knopf, solange du lebst.
- **Welt:** Pfeile, Markierungen, Umrisse und Objekte einzelner Rollen fehlen. Ein unsichtbarer Spieler, den nur dein Team als Schatten sieht, fehlt ganz.
- **Töne:** Das Stream-Fenster trägt nur das Bild, den Ton nimmt OBS vom Spiel. Private Fähigkeitstöne von The Other Roles (Hack, Biss, Schild, Spur und weitere) spielt das Spiel deshalb nicht ab, solange das Stream-Fenster läuft, auch nicht für dich. Abschaltbar im Menü.
- **Hauptmenü, Lobby und Endbildschirm** gehen unverändert in den Stream. Ausnahme: Patchnotes von "TOR - Host Tools" fehlen (Update-Ankündigung, "New in"-Tafel und Notizen im Mod Manager). Solange sie offen sind, fehlen dort auch andere Einblendungen, die Mods über das Bild legen.

Im Zweifel bleibt der Stream dicht: Kann die Mod für ein Bild keine gültige öffentliche Fassung liefern, zeigt das Stream-Fenster ein graues Standbild mit dem Grund. Das echte Bild geht nie in das Stream-Fenster.

## Menü und Tasten

Knopf **Smokescreen...** im Optionsmenü von Among Us oder Taste **F3**. Das Menü und die Statuszeile erscheinen nur im Spielfenster, nie im Stream.

| Eintrag | Config | Standard | Wirkung |
|---|---|---|---|
| Add to OBS | | | Legt das Stream-Fenster in der aktuellen OBS-Szene an, siehe oben. |
| Activation | `[General] Activation` | `StreamerMode` | `StreamerMode`: aktiv, solange der Streamer-Modus des Spiels an ist. `Always`: immer. `Off`: kein Fenster, keine Kosten. |
| Pause stream | `[General] PauseKey` | `F7` | Standbild im Stream bis zum nächsten Druck. Gilt nur für die Sitzung. |
| Status line | `[General] StatusOverlay` | `true` | Kleine Statuszeile links unten im Spielfenster: live, paused, fallback oder still image mit Grund. |
| Mute private role sounds | `[Audio] NeutralRoleSounds` | `true` | Private Rollentöne werden nicht abgespielt, solange das Stream-Fenster läuft. |
| Show stream window | | | Holt das Stream-Fenster fünf Sekunden vor das Spiel, auch wenn du es weggezogen hattest. |
| Menü öffnen | `[General] MenuKey` | `F3` | Esc schließt. |

Datei: `BepInEx/config/com.daunknown.smokescreen.cfg`. Die Einträge `Enabled` und `OnlyInStreamerMode` aus 1.0.0 werden einmal in `Activation` übernommen, `NeutralRoleSounds` gilt weiter. Alle anderen alten Einträge haben keine Wirkung mehr.

## Kosten und Ausfallwege

Die öffentliche Fassung wird in jedem Bild zusätzlich gezeichnet. Gemessen sind rund 2 ms je Bild bei 1920 x 1080 im Fenster und rund 1 ms bei 2560 x 1440 randlos. Das Stream-Fenster übernimmt automatisch die Qualität des Spiels: seine Bildfläche hat immer genau die Auflösung von Among Us (das Fenster lässt sich nicht kleiner oder größer ziehen, ein Auflösungswechsel im Spiel zieht es mit), jedes Spielbild geht hinein, also mit derselben Bildrate wie im Spiel, und die Kantenglättung folgt der Grafikeinstellung des Spiels.

Das Bild gelangt über die Grafikkarte in das Stream-Fenster (Direct3D 11). Fällt dieser Weg aus, wechselt die Mod auf einen Weg über den Hauptspeicher. Fällt auch der aus, bleibt das Standbild. Das Spiel läuft in jedem Fall weiter, das Log nennt den Grund.

## Grenzen

- Windows mit Desktopkomposition. Unter Windows 7 mit Basis-Design kann eine Fensteraufnahme des verdeckten Stream-Fensters das Spiel darüber zeigen. Die Mod warnt dann mit einem roten Balken im Spielfenster.
- Der Ton hat keine eigene öffentliche Fassung. Stummgeschaltet werden nur die privaten Fähigkeitstöne von The Other Roles. Töne anderer Mods und der Intro-Ton des Teams gehen unverändert in die Aufnahme.
- Anzeigen fremder Mods kennt die Maske nur, wenn sie sich anmelden (siehe unten). Unknown's Collection ist abgedeckt.
- **Add to OBS** gibt es nur für OBS Studio ab Version 28 unter Windows. Andere Programme (Streamlabs, Twitch Studio) nehmen das Fenster von Hand auf.
- Geprüft ist mit OBS 32.2, nicht mit jeder OBS-Version. Deshalb Schritt 4 oben.

## Schnittstelle für andere Mods

Was nur der lokale Spieler sehen darf, meldet eine Mod über den öffentlichen Typ `UnknownsSmokescreen.Masking.PublicFrame` an. Angemeldete Renderer fehlen in der öffentlichen Fassung und bleiben im Spielfenster unverändert.

| Statische Methode | Wirkung |
|---|---|
| `RegisterPrivate(UnityEngine.Renderer renderer)` | Der Renderer fehlt öffentlich. |
| `RegisterPrivateTree(UnityEngine.GameObject root)` | Jeder Renderer unter `root` fehlt öffentlich, auch später hinzugefügte. |
| `UnregisterPrivate(renderer)`, `UnregisterPrivateTree(root)` | Hebt die Anmeldung auf. |

```csharp
// Auf dem Unity-Hauptthread, sobald der eigene Renderer angelegt ist. Ohne Smokescreen passiert nichts.
var api = HarmonyLib.AccessTools.TypeByName("UnknownsSmokescreen.Masking.PublicFrame");
api?.GetMethod("RegisterPrivate", new[] { typeof(UnityEngine.Renderer) })?.Invoke(null, new object[] { ownMarkerRenderer });
```

Zerstörte Objekte fallen von selbst aus der Liste. IMGUI zeichnet die öffentliche Fassung nie.

## Installation und Build

Nur der lokale Spieler braucht die Mod. Sie sendet keine RPCs und verändert The Other Roles nicht.

`dotnet build -c Release` erzeugt `bin/Release/net6.0/UnknownsSmokescreen.dll`. Die Quellen liegen in vier Teilen: Plugin, Menü und Verdrahtung im Wurzelordner, die öffentliche Fassung in `src/Masking`, das Stream-Fenster in `src/Output`, die Verbindung zu OBS in `src/Obs`. Das Projekt hat keine Kopierziele in eine Spielinstallation.

GPL-3.0-or-later, siehe [LICENSE](LICENSE).
