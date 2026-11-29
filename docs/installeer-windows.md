# Windows x64-preview installeren

De GitHub Actions-workflow bouwt vanuit broncode: AngryDesk.exe, AngryDesk-Setup-x64.exe en AngryDesk-x64.zip. Hij controleert de binaire bestanden met Microsoft Defender en SHA-256. De installatieproef gebruikt een Windows Server-runner. De workflow publiceert geen openbare release.

Na vrijgave door de projecteigenaar: vergelijk de SHA-256 van het ontvangen pakket met de waarde uit het bijbehorende buildrapport en gebruik de x64-installer. AngryDesk wordt per gebruiker geïnstalleerd zonder automatische start. Verwijder het programma via **Instellingen → Apps → Geïnstalleerde apps**. De gegevens in `%LocalAppData%\AngryDesk` blijven beschikbaar bij updates en verwijdering.

In **Schermsessie** kiest de host het te delen beeldscherm en de beeldkwaliteit. De host moet het verbindingsverzoek goedkeuren. De huidige functie werkt met een lokale uitnodiging en TLS 1.3. Windows 10, CGNAT en internetsessies zijn nog geen bewezen gebruiksscenario's.

De installer accepteert Windows 10 x64 vanaf build 17763, waaronder Enterprise LTSC 2019 (1809). Schermsessies gebruiken TLS 1.3 of TLS 1.2 met ECDHE en AES-GCM. De laagste Windows-versie is nog niet op een fysiek testapparaat bevestigd.
