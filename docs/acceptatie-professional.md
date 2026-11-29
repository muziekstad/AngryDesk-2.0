# AngryDesk 2.0 Professional – acceptatie en beveiliging

## Uitgevoerd

De [Windows-run van a545bd9](https://github.com/muziekstad/AngryDesk-2.0/actions/runs/46182669240) bouwde de Windows x64-EXE, installer en draagbare ZIP op een schone GitHub-hosted Windows Server-runner. De tests controleerden het lokale adresboek, de permanente ID, favorieten, opgeslagen verbindingen, loopback-TLS en weigering van een afwijkend certificaat. De workflow heeft SHA-256 gecontroleerd, Defender met actuele definities uitgevoerd en installatie, herinstallatie van dezelfde build en verwijdering gecontroleerd. De installatieproef bevestigde behoud van een testbestand in de gegevensmap. Zij bevestigt geen update tussen twee verschillende versies.

## Onderzoek van de virussignalering

De oorspronkelijke gemarkeerde Windows-build 0.8.0 en detectiegegevens waren niet beschikbaar in de onderzochte bron. De beschikbare browserclient, de huidige Windows-preview en de Go-relay zijn in eerdere broncontroles onderzocht. De Go-relay controleert Ed25519-bewijs voor aanbiedingen en geeft daarna streams door. De Windows-app gebruikt voor lokale sessies een afzonderlijk TLS-protocol en is nog niet met de relay geïntegreerd. Historische gebundelde binaire bestanden zijn niet hergebruikt; de originele melding is niet verklaard en de huidige scan is geen uitspraak over die oude build.

## Open vóór vrijgave

- Windows 10/11 x64-praktijktests en een schermsessie op twee afzonderlijke computers, inclusief beeldschermwissel, uitval en duurtest.
- Eigen internetrelay en aanwezigheidsdienst, NAT/CGNAT, connectieherstel en metingen met minstens 500 registraties en gelijktijdige sessies.
- Toegangsintrekking, optionele vaste wachtwoordtoegang en 2FA, klembord, bestanden, bediening en optionele Windows-service.
- Update tussen versies, ondertekening, onafhankelijke malware- en beveiligingscontrole en toestemming voor vrijgave.
- Oude 0.8.0-detectie onderzoeken zodra de exacte detectiegegevens en veilige toegang tot het origineel beschikbaar zijn.

De workflow heeft geen publicatiestap. De EXE, installer en ZIP blijven in de buildomgeving.
