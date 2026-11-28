# AngryDesk Windows-preview

De Windows-client gebruikt WinForms en .NET 10. Het lokale adresboek ondersteunt maximaal 500 computers. De verbindingsmotor moet nog worden toegevoegd.

Bouw met `dotnet publish windows/AngryDesk.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true`.

Het adresboek staat in `%LocalAppData%\AngryDesk\address-book.json`. GitHub Actions bouwt de Windows-preview, test het adresboek in het gebouwde programma en controleert de binaire bestanden met Microsoft Defender en SHA-256. De workflow publiceert geen uitvoerbare bestanden.

De apparaat-ID wordt per Windows-gebruikersprofiel vastgelegd in `%LocalAppData%\AngryDesk\device-id`. Dezelfde ID blijft bij een volgende start beschikbaar zolang het profielbestand behouden blijft. De ID is een identificatiemiddel en vormt op zichzelf geen bewijs van identiteit, toegangsrecht of relayregistratie.

De knop **Schermsessie** opent een experimentele LAN-sessie voor meekijken. De host deelt handmatig het lokale adres en de tijdelijke uitnodiging via een vertrouwd kanaal. Na een verbindingsverzoek moet de host expliciet toestemming geven. Het venster toont de sessiestatus en kan het delen stoppen. TLS 1.3 is vereist. Relay, schermbediening en praktijktests tussen twee computers staan open.
