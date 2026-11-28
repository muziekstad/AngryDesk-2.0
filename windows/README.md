# AngryDesk Windows-preview

De Windows-client gebruikt WinForms en .NET 10. Het lokale adresboek ondersteunt maximaal 500 computers. De verbindingsmotor moet nog worden toegevoegd.

Bouw met `dotnet publish windows/AngryDesk.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true`.

Het adresboek staat in `%LocalAppData%\AngryDesk\address-book.json`. GitHub Actions bouwt de Windows-preview, test het adresboek in het gebouwde programma en controleert de binaire bestanden met Microsoft Defender en SHA-256. De workflow publiceert geen uitvoerbare bestanden.

De apparaat-ID wordt per Windows-gebruikersprofiel vastgelegd in `%LocalAppData%\AngryDesk\device-id`. Dezelfde ID blijft bij een volgende start beschikbaar zolang het profielbestand behouden blijft. De ID is een identificatiemiddel en vormt op zichzelf geen bewijs van identiteit, toegangsrecht of relayregistratie.
