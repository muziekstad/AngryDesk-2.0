# Acceptatietests AngryDesk 2.0

| Onderdeel | Resultaat |
| --- | --- |
| JavaScript-syntaxis | Lokaal geslaagd voor client.js, address-book.mjs en address-book-ui.mjs. |
| Adresboek met 500 apparaten | Lokaal geslaagd op moduleniveau. Toevoegen tot 500, weigeren van nummer 501, hernoemen zonder duplicaat en opnieuw toevoegen na verwijderen. |
| Apparaat-ID | Lokaal geslaagd voor validatie van numerieke en canonieke relay-ID's. Permanent behoud is niet getest. |
| Railway-configuratie | TOML lokaal geparseerd. Toepassing op Railway en HTTP-controle zijn niet getest. |
| LAN, twee internetverbindingen en netwerkherstel | Niet uitgevoerd. Er is geen Windows-hostclient in de onderzochte bron. |
| Automatisch opslaan, aanwezigheid en authenticatie | Niet uitgevoerd. Er is geen geautoriseerde sessie in de browserclient. |
| 500 geregistreerde apparaten, gelijktijdige sessies en duurtest | Niet uitgevoerd. De adresboektest meet geen servercapaciteit. |
| Schone Windows-build, installatie, updates en gedragstest | Niet uitgevoerd. Er is geen Windows-buildbron of installer in de onderzochte repository. |
| Defender, onafhankelijke malwarecontrole en releasehashes | Geen releaseartefacten gebouwd of gescand. |

Het browseradresboek is handmatig te gebruiken via HTTPS in een browser met Web Locks. Deze oplevering heeft geen release-status.
