# Third-party code and services

## Code

- Undercroft Receiver is under the [MIT License](../LICENSE).
- Portions of the receiver implementation come from [KiwiDX](https://github.com/noakmilo/KiwiDX). Its original [MIT notice](../THIRD-PARTY-KIWIDX.txt) is preserved.
- [NAudio 2.2.1](https://github.com/naudio/NAudio/tree/v2.2.1) is a NuGet dependency. Its [MIT notice](../THIRD-PARTY-NAUDIO.txt) is included.
- The official Windows ZIP is framework-dependent: it contains the managed application and the Microsoft .NET SDK-generated apphost, but no bundled .NET runtime. The apphost license and notices ship in DOTNET-APPHOST-LICENSE.txt and DOTNET-APPHOST-NOTICES.txt. Users install the Microsoft .NET Desktop Runtime separately. Windows runtime components are separately licensed by Microsoft. See [.NET redistribution guidance](https://github.com/dotnet/core/blob/main/license-information.md) before redistributing build output. A software license is not a license for RF material heard through the app.

## Data and network services

No third-party directory, schedule, or forecast datasets are bundled. Files requested by the user may be cached locally. Public access does not mean the datasets can be republished; check the provider’s terms for your use.

- [Receiverbook](https://www.receiverbook.de/map): receiver listings.
- [EiBi](https://www.eibispace.de/), [HFCC](https://new.hfcc.org/data/), [WRMI](https://wrmi.net/schedule/), and [WBCQ](https://www.wbcq.com/schedule/): schedules and program information.
- Weather data by [Open-Meteo](https://open-meteo.com/) under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Undercroft converts units and formats conditions for display. [Open-Meteo free endpoint terms](https://open-meteo.com/en/terms) are separate from the data license and apply to noncommercial use; do not assume the free endpoint is available for commercial deployments.
- City search uses [GeoNames](https://www.geonames.org/export/) under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) via [Open-Meteo geocoding](https://open-meteo.com/en/docs/geocoding-api); results are formatted for display. US postal lookup uses [Zippopotam.us](https://docs.zippopotam.us/docs/v1/).

## Additional receiver services

- [ZstdSharp.Port](https://github.com/oleg-st/ZstdSharp) (MIT) decompresses the UberSDR PCM stream. Full notice: THIRD-PARTY-ZSTDSHARP.txt.
- [UberSDR](https://ubersdr.org/), [SDRconnect](https://sdrplay.com/websocket-api/), and [FM-DX Webserver](https://fmdx.org/projects/webserver.php) are separately operated. Undercroft implements receive-only clients for their interfaces and does not bundle their server software.
