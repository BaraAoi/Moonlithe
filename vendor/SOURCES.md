# Components

The night landscape uses the [near side of the Moon, LRO mosaic](https://commons.wikimedia.org/wiki/File:Moon_nearside_LRO.jpg), NASA / GSFC / Arizona State University. Public domain in the United States. The original JPEG is bundled locally and framed and tinted by Moonlithe at display time.

Moonlithe runs the selected upstream programs as separate processes. The release includes the notices in this directory.

- **sing-box 1.14.12**, copyright 2022 nekohasekai, GPL-3.0-or-later with the additional naming condition in [sing-box.LICENSE](sing-box.LICENSE). [Corresponding source, including build scripts](https://github.com/SagerNet/sing-box/tree/v1.14.12) · [source archive](https://github.com/SagerNet/sing-box/archive/refs/tags/v1.14.12.tar.gz) · [upstream binaries](https://github.com/SagerNet/sing-box/releases/tag/v1.14.12) · [GPL text](GPL-3.0.txt). Only sing-box.exe is used. The optional Cronet TLS engine is not used.
- **ByeDPI 0.17.3** (ciadpi.exe), copyright 2024 hufrea, [MIT](ByeDPI.LICENSE). [Source](https://github.com/hufrea/byedpi/tree/v0.17.3) · [upstream binaries](https://github.com/hufrea/byedpi/releases/tag/v0.17.3).

- **zapret-discord-youtube 2.0.0**, copyright 2016–2026 bol-van and 2024–2026 Flowseal. [MIT and third-party notices](zapret.LICENSE) · [release](https://github.com/Flowseal/zapret-discord-youtube/releases/tag/2.0.0) · [profile and Lua sources](https://github.com/Flowseal/zapret-discord-youtube/tree/2.0.0) · [zapret2 source](https://github.com/bol-van/zapret2/tree/038c97e5819df10f8e8c22a2f1fffe57f2f7379b). Moonlithe adapts the domain, media and voice sections of all 24 general profiles to the selected services. An optional full-profile mode uses the original 24 sets of winws2 arguments with upstream default options, excluding empty user lists. The winws2 runtime, Lua files, data files, domain lists and IP exclusions are unchanged. No batch files or third-party service installers are run.
  - [WinDivert source and licenses](https://github.com/basil00/WinDivert) (LGPLv3 or GPLv2), unmodified WinDivert.dll and WinDivert64.sys from that release.
  - [Cygwin](https://cygwin.com/licensing.html), copyright 1996–2023 Cygwin Authors. Unmodified cygwin1.dll 3.4.10. [Source](https://cygwin.com/git/?p=newlib-cygwin.git;a=tree;hb=cygwin-3.4.10) · [source packages](https://cygwin.com/packages/summary/cygwin-src.html).

The Windows build script pins upstream ZIPs and runtime files by SHA-256. Moonlithe is an independent desktop client.

- **[Microsoft.Web.WebView2 1.0.4402.50](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4402.50)**. The application uses the managed Core library and Windows x64 loader. The binary distribution includes the SDK license and third-party notices under engine/WebView2.LICENSE and engine/WebView2.NOTICE.
