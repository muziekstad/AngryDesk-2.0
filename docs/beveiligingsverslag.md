# Beveiligingsverslag AngryDesk 2.0

## Onderzochte bron

- Client op `799d71e3297940e5604ba3018fb2f13664b1599f`. De bron bestaat uit een browserpagina en JavaScript voor lokale instellingen. De oudere wachtwoordfunctie bewaart versleutelde gegevens samen met de sleutel in IndexedDB. Zij vormt geen authenticatie voor remote desktop.
- Relay op `d0b62bdff050faa5f708d97eab1683c4ce79f73c`. De Go-relay verifieert sleutelbezit voor een aanbod en stuurt daarna bytes door. De client moet zelf eigenaarstoestemming, peer-authenticatie en end-to-endversleuteling afdwingen. Een relaykoppeling alleen levert die eigenschappen niet. De bron begrenst wachtende aanbiedingen en verbindingen; geregistreerde apparaten, maximale sessiecapaciteit en langdurige werking zijn niet gemeten.
- Relay-afhankelijkheid `github.com/coder/websocket v1.8.14` staat in go.mod en go.sum. Er is geen actuele kwetsbaarheidsscan of SBOM gegenereerd. Docker-basisimages zijn in de bestaande Dockerfile op tags geselecteerd.
- De oorspronkelijke Windows-build 0.8.0 was niet beschikbaar in de onderzochte bron. De refs 0.8.0 en v0.8.0 leverden geen commit op. De LummaStealer-detectie is daarmee niet verklaard. Er zijn geen historische EXE- of DLL-bestanden gebruikt.

## Railway

De oude dienst `angrydesk-relay` staat op SLEEPING met slaapstand ingeschakeld. Het ingestelde startcommando haalt een archief op via angrydesk.nl en controleert een vaste SHA-256 vóór uitvoering. De inhoud en herkomst van het archief zijn niet geverifieerd. De dienst `angrydesk-internet-relay` heeft een domein op poort 8080 en geen deployment. De bestaande Go-server luistert achter HTTPS via WebSocket op /tunnel en biedt /healthz. De browserclient spreekt geen van beide relayvarianten. De voorgestelde Railway-configuratie bouwt vanuit de Dockerfile en vraagt /healthz op. Er is geen productiewijziging uitgevoerd.

## Vrijgavestatus

Geen Windows-artefacten, Defender-resultaten, onafhankelijke scan, gedragstest, ondertekening, SBOM of releasehashes beschikbaar. De workflow in deze wijziging controleert de browserbron. Het Windows-build- en releaseproces moet nog worden geïmplementeerd. Er is geen versie vrijgegeven.
