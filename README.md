# TwitchTRA

Lokales Windows-Creator-Dashboard für Twitch. Die Anwendung erfasst live Zuschauerzahlen, vergleicht Follower-Listen und zeigt die durchschnittliche und maximale Zuschauerzahl je Kategorie.

## Einrichten

1. Als Entwickler im [Twitch Developer Console](https://dev.twitch.tv/console/apps) eine Anwendung registrieren. Als OAuth Redirect URL **`http://localhost:17563/callback`** eintragen und den Client-Typ auf **Public** setzen. Kein Client Secret wird benötigt.
2. Die öffentliche Client-ID einmalig in `AppConfig.cs` bei `ClientId` eintragen. Streamer müssen keine Client-ID eingeben.
3. Nach Abschluss der Anpassungen kann `build.ps1` mit Windows PowerShell ausgeführt werden: `powershell -ExecutionPolicy Bypass -File .\build.ps1`.
4. `TwitchTRA.exe` starten und auf **Mit Twitch verbinden** klicken. Die Anmeldung erfolgt im Standardbrowser mit OAuth und PKCE.

Windows mit .NET Framework 4.7.2 oder neuer und eine Internetverbindung sind erforderlich. Port 17563 muss auf dem lokalen Rechner frei sein.

## Verwendung und Grenzen

Solange TwitchTRA geöffnet und angemeldet ist, wird etwa jede Minute aktualisiert. Der Verlauf und der Vergleich pro Spiel basieren auf eigenen Live-Stichproben; sie sind keine vollständigen Twitch-Statistiken. Das Spielmittel ist der Durchschnitt der erfassten Stichproben, nicht der zeitgewichtete Durchschnitt. Offline-Zeiten werden nicht als null Zuschauer gezählt.

Mit **Live-Zuschauer verbergen** wird die aktuelle Zahl in der Statuszeile ausgeblendet; Verlauf und statistische Werte bleiben sichtbar und können Rückschlüsse auf die Live-Zahl ermöglichen. Die Erfassung läuft weiter. Die Einstellung wird lokal gespeichert.

Die Statuszeile zeigt zusätzlich die Zahlen des **letzten Streams**: Bei jeder Aktualisierung wird die neueste vergangene Übertragung (VOD) von Twitch abgerufen und mit Datum, Aufrufzahl und Dauer angezeigt; der Titel erscheint im Tooltip. Dafür muss auf Twitch die Speicherung vergangener Übertragungen aktiviert sein, sonst wird **keine Aufzeichnung** angezeigt. Die Aufrufzahl ist die VOD-Aufrufzahl von Twitch, nicht die Live-Zuschauerzahl.

Die neue Registerkarte **Statistik** zeigt Zuschauer und Spiele für die letzten 30 Kalendertage einschließlich heute in Lokalzeit. Unter **Tagesverlauf** stehen je Tag Durchschnitt, Maximum, Stichprobenzahl und erfasste Spiele; unter **Spiele** werden Durchschnitt, Maximum und Stichprobenzahl je Kategorie im selben Zeitraum verglichen. Die Zusammenfassung zeigt den Durchschnitt aller Stichproben, das Maximum und die Anzahl erfasster Kategorien. Tage ohne Stichproben erscheinen als **Keine Erfassung** mit fehlenden Zuschauerwerten, nicht als null Zuschauer. Bereits gespeicherte Daten werden verwendet; Daten vor der ersten Nutzung oder während geschlossener App können nicht nachträglich abgerufen werden.

Die Registerkarte **Clips (24h)** ruft Twitch-Clips ab, die ausschließlich innerhalb der letzten 24 Stunden erstellt wurden. Sie zeigt Titel, Erstellungszeit und den Twitch-Link; Clips werden nicht eingebettet oder heruntergeladen. Die Liste wird bei der regulären Aktualisierung erneuert.

Beim ersten erfolgreichen Abruf dient die vollständige Follower-Liste als Ausgangsstand. Spätere Änderungen werden durch Listenvergleich erkannt. Twitch bietet kein Unfollow-Ereignis: Wer zwischen zwei Abrufen folgt und wieder entfolgt, ist nicht erkennbar. Zeitpunkte sind Erkennungszeitpunkte; entfernte oder gesperrte Konten können ebenfalls als Entfolgung erscheinen. Änderungen während der Seitennavigation können den Vergleich beeinflussen; bei erkennbar unvollständigen Listen wird er abgebrochen. Bei vielen Followern kann der Abruf länger dauern bzw. an Twitch-Rate-Limits scheitern.

Daten liegen unter `%LOCALAPPDATA%\TwitchTRA` pro Twitch-Konto; Zugriffstokens werden mit Windows DPAPI für den aktuellen Windows-Benutzer geschützt. **Abmelden** entfernt die lokal gespeicherten Tokens, nicht die Statistik. Die Twitch-Berechtigung kann zusätzlich in den Twitch-Verbindungseinstellungen widerrufen werden. Für historische Daten vor der ersten Nutzung und während geschlossener App besteht keine Erfassung.

Die Registerkarte **Moderation** erfasst die von Twitch per EventSub gemeldeten Aktionen aller Kanalmoderatoren, darunter Bans, Timeouts, gelöschte Nachrichten und Änderungen der Chat-Einstellungen. Sie zeigt den Erfassungszeitpunkt, Moderator, Aktion, gegebenenfalls betroffene Person und Grund. Nachrichteninhalte werden nicht gespeichert. Die Verbindung wird nach Unterbrechungen erneut aufgebaut; während einer Trennung oder bei geschlossener App können Ereignisse fehlen. Frühere Twitch-Moderationsprotokolle werden nicht importiert. Für diese Funktion verlangt Twitch mehrere lesende Moderationsberechtigungen; bestehende Nutzer müssen nach Einführung der Funktion erneut zustimmen.

Unter **Abos & Bits** zeigt TwitchTRA die von Twitch gemeldete aktuelle Abo-Zahl sowie lokal erfasste Abo-Eingänge, Abo-Enden und Bits-Nutzungen. Die Ereigniszähler sind keine vollständige Abrechnung oder Einnahmensumme. Twitch meldet Abo-Eingänge auch bei Geschenken und Produktwechseln, jedoch nicht bei automatischen Verlängerungen. Ein Abo-Ende bedeutet nicht zwingend, dass der Nutzer kein Abo mehr hat, etwa bei einem Wechsel der Abo-Stufe. Zukünftige Ablaufdaten sind über diese Schnittstelle nicht verfügbar. Bits-Zahlen umfassen Cheers und Power-ups, aber keine Bits-Transaktionen in Extensions. Werden einzelne EventSub-Typen nicht zugelassen, wird dies im Verbindungsstatus angezeigt; **Aktualisieren** startet die Verbindung und Einrichtung erneut.

Für Abos und Bits sind die zusätzlichen Twitch-Berechtigungen `channel:read:subscriptions` und `bits:read` erforderlich. Bereits angemeldete Nutzer müssen sich erneut anmelden und zustimmen. Abo-Daten können je nach Twitch-Konto und Berechtigung nicht verfügbar sein; Fehler werden angezeigt statt als null ausgegeben. Ereignisse werden nur während aktiver Verbindung erfasst und bei Verbindungsunterbrechungen nicht nachgeliefert.

Unter **Ereignisse** lassen sich Follower-Änderungen, Moderationsaktionen und Abo- und Bits-Ereignisse gemeinsam nach Woche oder Monat anzeigen. Die Pfeile wechseln den Zeitraum, **Heute** führt zum aktuellen Zeitraum zurück. Wochen beginnen am Montag; die Einordnung erfolgt nach dem lokal angezeigten Erfassungszeitpunkt.

## Updates über GitHub

Über **Updates** kann die App nach dem neuesten stabilen Release von `or4cl3m-org/TwitchTRA` suchen. Nach Bestätigung wird das Update heruntergeladen, anhand des von GitHub gelieferten SHA-256-Werts und der Programmversion geprüft und nach dem Schließen der App installiert. Danach startet TwitchTRA neu; lokale Statistiken und Einstellungen bleiben erhalten. Die Prüfung findet nur auf Knopfdruck statt. Die EXE muss sich in einem beschreibbaren Ordner befinden; in der DLL-Vorschau ist keine Installation möglich.

Für jedes Release muss der Entwickler `CurrentVersion` in `Updater.cs` erhöhen (Format `1.2.3`), die EXE anschließend neu bauen und ein öffentliches, stabiles GitHub-Release mit passendem Tag, z. B. `v1.2.3`, und genau einem Asset `TwitchTRA.exe` veröffentlichen. Das Asset muss in der GitHub-API einen `sha256`-Digest besitzen. Ohne öffentliches Release ist keine Updateprüfung möglich. Der Digest prüft die Integrität gegenüber den über HTTPS abgerufenen GitHub-Metadaten; er ist keine unabhängige digitale Signatur.

## Tests

`powershell -ExecutionPolicy Bypass -File .\test.ps1`
