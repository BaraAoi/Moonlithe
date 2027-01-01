# Components

Forest.png is a generated illustration for Moonlithe. The optional Ice landscape is an original WPF vector drawing.

Moonlithe runs the selected upstream programs as separate processes. The release includes the notices in this directory.

- **sing-box 1.14.12**, copyright 2022 nekohasekai, GPL-3.0-or-later with the additional naming condition in [sing-box.LICENSE](sing-box.LICENSE). [Corresponding source, including build scripts](https://github.com/SagerNet/sing-box/tree/v1.14.12) · [source archive](https://github.com/SagerNet/sing-box/archive/refs/tags/v1.14.12.tar.gz) · [upstream binaries](https://github.com/SagerNet/sing-box/releases/tag/v1.14.12) · [GPL text](GPL-3.0.txt). Only sing-box.exe is used. The optional Cronet TLS engine is not used.
- **ByeDPI 0.17.3** (ciadpi.exe), copyright 2024 hufrea, [MIT](ByeDPI.LICENSE). [Source](https://github.com/hufrea/byedpi/tree/v0.17.3) · [upstream binaries](https://github.com/hufrea/byedpi/releases/tag/v0.17.3).

- **Xray-core 26.12.22** (xray.exe), copyright XTLS and contributors, [MPL 2.0](xray.LICENSE). [Source](https://github.com/XTLS/Xray-core/tree/v26.12.22) · [upstream binaries](https://github.com/XTLS/Xray-core/releases/tag/v26.12.22). Unmodified. It carries only the servers that sing-box cannot: VLESS Encryption, XHTTP and the Xray masks.

- **zapret-discord-youtube 2.0.0**, copyright 2016–2026 bol-van and 2024–2026 Flowseal. [MIT and third-party notices](zapret.LICENSE) · [release](https://github.com/Flowseal/zapret-discord-youtube/releases/tag/2.0.0) · [profile and Lua sources](https://github.com/Flowseal/zapret-discord-youtube/tree/2.0.0) · [zapret2 source](https://github.com/bol-van/zapret2/tree/038c97e5819df10f8e8c22a2f1fffe57f2f7379b). Moonlithe adapts the domain, media and voice sections of all 24 general profiles to the selected services. An optional full-profile mode uses the original 24 sets of winws2 arguments with upstream default options, excluding empty user lists. The winws2 runtime, Lua files, data files, domain lists and IP exclusions are unchanged. No batch files or third-party service installers are run.
  - [WinDivert source and licenses](https://github.com/basil00/WinDivert) (LGPLv3 or GPLv2), unmodified WinDivert.dll and WinDivert64.sys from that release.
  - [Cygwin](https://cygwin.com/licensing.html), copyright 1996–2023 Cygwin Authors. Unmodified cygwin1.dll 3.4.10. [Source](https://cygwin.com/git/?p=newlib-cygwin.git;a=tree;hb=cygwin-3.4.10) · [source packages](https://cygwin.com/packages/summary/cygwin-src.html).

- **Ice, part of [led-ui](https://github.com/LazerProOk1/led-ui/tree/14d78a8a38a8bbb6341ab8bdc9e57b50a4992f86)**, copyright 2026 LazerProOk1, [MIT](led-ui.LICENSE). The dark theme, sizes and motion are rewritten for WPF in src/App.xaml and src/Ice.cs. src/IconData.cs has the shapes and the motion of 45 of its icons. The shapes come from [Lucide](https://github.com/lucide-icons/lucide) (ISC, MIT) and [Tabler](https://github.com/tabler/tabler-icons) (MIT), the motion from [Lucide Animated](https://github.com/pqoqubbw/icons) and [Animate UI](https://github.com/imskyleen/animate-ui/tree/38b917762e3b6059c06a7af703071ba11a89091e) (both MIT). All notices are in the same file.
- **Marks of 116 services** in src/BrandData.cs, notices in [logos.LICENSE](logos.LICENSE). Names and marks belong to their owners. They only show which service a rule is about and do not mean any connection with it.
  - 98 from Simple Icons [13.21.0](https://github.com/simple-icons/simple-icons/tree/13.21.0) and [16.42.0](https://github.com/simple-icons/simple-icons/tree/16.42.0), [CC0 1.0](https://github.com/simple-icons/simple-icons/blob/13.21.0/LICENSE.md).
  - ВКонтакте, Кинопоиск, Rutube and Ozon from [theSVG](https://github.com/glincker/thesvg), MIT. LinkedIn, Grok and Midjourney from [Boxicons Brands](https://github.com/box-icons/boxicons-core), MIT. Disney+, Prime Video and Авито from [Custom Brand Icons](https://github.com/elax46/custom-brand-icons), MIT.
  - Copilot from [MingCute](https://github.com/Richard9394/MingCute), Xbox from [Remix Icon](https://github.com/cyberalien/RemixIcon), Hulu from [Material Design Icons](https://github.com/Templarian/MaterialDesign), all Apache 2.0. Minecraft from [File Icons](https://github.com/file-icons/icons), ISC.
  - Amazon and Nintendo from [CoreUI Brands](https://github.com/coreui/coreui-icons), Сбер from [Cryptocurrency Icons](https://github.com/atomiclabs/cryptocurrency-icons), all CC0 1.0. Яндекс from [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Yandex_icon.svg), a simple shape in the public domain.
  - The shapes are rewritten as WPF paths. Some are cut to the sign without the word, and the colours are set for small tiles.
- **[circle-flags 2.8.3](https://github.com/HatScripts/circle-flags/tree/v2.8.3)**, copyright 2026 HatScripts, [MIT](maps.LICENSE). src/Flags.txt has the shapes of 135 of its flags, rewritten as WPF paths.
- **[world-atlas 2.0.2](https://github.com/topojson/world-atlas/tree/v2.0.2)**, copyright 2013–2019 Michael Bostock, [ISC](maps.LICENSE), made from [Natural Earth](https://www.naturalearthdata.com/) (public domain). src/World.bin is its map of countries at 1:50,000,000, drawn with a step of a quarter of a degree. The map helps to choose a server and does not express an opinion on borders.

## Downloaded by the user

These files are not part of the release. **Движки** downloads them after a click, from the GitHub release at the given link. GitHub's own SHA-256 is required and compared before installation and before every start.

- **zapret-discord-youtube**, a later release than the one above, under the same notices. Moonlithe reads its 24 or more general profiles as text and unpacks only bin, lua and lists. Batch files are neither unpacked nor run.
- **[tg-ws-proxy](https://github.com/Flowseal/tg-ws-proxy)**, copyright 2026 Flowseal, [MIT](https://github.com/Flowseal/tg-ws-proxy/blob/main/LICENSE). The unmodified TgWsProxy_windows.exe runs as a separate process with its own folder for settings.

The Windows build script pins upstream ZIPs and runtime files by SHA-256. Moonlithe is an independent desktop client.

- **[Microsoft.Web.WebView2 1.0.4402.50](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4402.50)**. The application uses the managed Core library and Windows x64 loader. The binary distribution includes the SDK license and third-party notices under engine/WebView2.LICENSE and engine/WebView2.NOTICE.
- **[ZXing.Net 0.16.11](https://www.nuget.org/packages/ZXing.Net/0.16.11)**, by Michael Jahn, a port of [ZXing](https://github.com/zxing/zxing), [Apache 2.0](zxing.LICENSE). [Source](https://github.com/micjahn/ZXing.Net). The unmodified zxing.dll finds QR codes in pictures and on the screen. It has no other dependencies.
