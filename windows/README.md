# AngryDesk Windows-preview

De Windows-client gebruikt WinForms, .NET 10 en de geïnstalleerde RustDesk-client. Bouw met `dotnet publish windows/AngryDesk.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true`.

De gebruiker installeert RustDesk afzonderlijk vanuit het officiële RustDesk-project, kiest een computer-ID en start de verbinding via AngryDesk. RustDesk toont de sessie en handelt toestemming, authenticatie en bediening af volgens de instellingen op beide apparaten. AngryDesk bundelt RustDesk niet, wijzigt geen RustDesk-instellingen en downloadt geen uitvoerbare bestanden. De RustDesk-instellingen bepalen welke servers worden gebruikt. De AngryDesk Go-relay is geen RustDesk-server.

Het adresboek wordt handmatig bijgehouden in `%LocalAppData%\AngryDesk\address-book.json`. Deze preview kan in GitHub Actions worden gebouwd en voert daar een adresboektest uit op het gebouwde programma. De workflow publiceert geen uitvoerbare bestanden. De Windows-installatie, onafhankelijke beveiligingscontrole en remote acceptatietests blijven nodig voordat een release mogelijk is.
