<p align="center">
  <img src="docs/images/logo.png" width="128" height="128" alt="Veil Lite">
</p>

<h1 align="center">Veil Lite</h1>

<p align="center">
  A fast VPN client for Windows.<br>
  Free and open source.
</p>

<p align="center">
  <a href="https://github.com/duxl3ss/Veil-Lite/releases/latest/download/Veil-Lite-win-x64.zip"><img src="docs/badges/download-en.svg" alt="Download Veil Lite for Windows x64 (ZIP)" align="middle"></a> ·
  <a href="#quick-start">Quick start</a> ·
  <a href="Windows/README.md">Guide</a> ·
  <a href="#rus-mode">RUS mode</a> ·
  <a href="#building-from-source">Build</a>
</p>

<p align="center">
  <a href="https://github.com/duxl3ss/Veil-Lite/releases/latest"><img src="docs/badges/version.svg" alt="Release v0.1.1"></a>
  <a href="LICENSE"><img src="docs/badges/license.svg" alt="License GPL v3"></a>
  <a href="Windows/Veil.csproj"><img src="docs/badges/runtime.svg" alt=".NET 10"></a>
  <a href="Windows/README.md"><img src="docs/badges/windows.svg" alt="Windows x64"></a>
  <a href="Core/README.md"><img src="docs/badges/core.svg" alt="core veil-core"></a>
</p>

<p align="center">
  <a href="README.en.md">English</a> ·
  <a href="README.md">Русский</a> ·
  <a href="https://github.com/duxl3ss/Veil-Lite/releases/tag/v0.1.1">What’s new in 0.1.1</a> ·
  <a href="CHANGELOG.md">Changelog</a>
</p>

<p align="center">
  <img src="docs/images/cover-en.png" width="100%" alt="Veil Lite for Windows in dark, light and compact layouts">
</p>

---

**Veil Lite** is an independent Windows fork of [Veil for macOS](https://github.com/The-Veil-Foundation/veil-macos) with a WPF interface and a [network core written in Rust](Core/README.md). Connect through the Windows system proxy or TUN using your own server or subscription.

| No telemetry | Performance | RUS mode |
| :--- | :--- | :--- |
| Veil Lite collects no usage statistics and sends no traffic reports. | Switch between compatible servers without restarting the network core. | Reach listed Russian sites directly while keeping the VPN on for other traffic. |

<p align="center">
  <picture>
    <source media="(prefers-reduced-motion: reduce)" srcset="docs/images/main-dark-en.png">
    <img src="docs/images/veil-lite-en.gif" width="872" alt="Checking one subscription’s latency, filtering for VLESS, selecting Frankfurt and enabling RUS in the same window">
  </picture>
  <br>
  <sub>Preview mode · The servers and ping times are examples. The VPN is disconnected. · <a href="docs/images/veil-lite-en.gif">Watch the GIF</a></sub>
</p>

**New in 0.1.1** — refresh a subscription, check its latency or open its settings from the buttons next to its name. Click again to stop a refresh or test. Press <kbd>Ctrl</kbd> + <kbd>,</kbd> to open settings in the same window. Your place in the server list is preserved.

## Quick start

1. [Download the Windows x64 ZIP](https://github.com/duxl3ss/Veil-Lite/releases/latest/download/Veil-Lite-win-x64.zip) and install [.NET Desktop Runtime 10 x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) if needed. Extract the entire archive into its own folder and run `VeilLite.exe`.
2. Click **Add** or press <kbd>Ctrl</kbd> + <kbd>N</kbd>. Paste a configuration, open a file, scan a QR code or confirm an HTTPS subscription URL.
3. Choose a server and a connection mode, then click **Connect**.

**Updating from 0.1.0.** Disconnect the VPN, quit Veil Lite from the system tray and extract the entire ZIP into the existing folder, replacing the old files. Start the app under the same Windows account to keep your profiles and settings.

**Proxy** works with apps that use the Windows system proxy settings. Other apps may connect directly.

**TUN** routes traffic through a virtual network adapter. Go to **Settings → Tunnel → Veil Lite service**, click **Install** and approve the Windows prompt. After installation, you can run the client without administrator privileges.

To explore the app with sample profiles, run `Preview.cmd`. To go straight to settings with the same sample data, run `Settings.cmd`.

| Dark theme | Light theme |
| :---: | :---: |
| [![Server list, protocols and ping times in the dark theme](docs/images/main-dark-en.png)](docs/images/main-dark-en.png) | [![Frankfurt selected with the RUS indicator visible in the light theme](docs/images/main-light-en.png)](docs/images/main-light-en.png) |

## Privacy

Veil Lite does not count active installations, send your device ID to your provider or upload diagnostics. Ping results, session duration and the status log stay on your device. Windows DPAPI protects your profiles in `%LOCALAPPDATA%\VeilLite\profiles.dat` under your Windows account.

While connecting and connected, the wave reacts to playback volume. Windows supplies only a numeric level. Veil Lite does not access the microphone or record audio. Turn on **Settings → General → Reduce motion** to disable the effect.

<details>
<summary><strong>When the client uses the network and what the recipient can see</strong></summary>

| Action | Network activity |
| :--- | :--- |
| Checking for updates | By default, the client checks GitHub for the [latest release](https://github.com/duxl3ss/Veil-Lite/releases/latest) once a day. GitHub sees the request’s source IP. You can turn off **Check for updates on GitHub** in **Settings → General**. |
| Importing or refreshing a subscription | At your request, the client contacts the HTTPS URL you confirmed. It bypasses the system HTTP proxy, sends no cookies and follows no redirects. The provider sees the source IP and the URL, including your subscription token. |
| Checking latency | When you start a test, the client contacts the servers over TCP or ICMP. Hysteria2, TUIC and WireGuard use ICMP to measure host latency. The server operator sees your IP. |
| Connecting | The client contacts the selected servers and DNS resolvers. Your routing rules determine where traffic goes. Auto-connect is off by default. |

An update check sends one `HEAD` request and reads the `Location` header without following the redirect. The request excludes the client version, installation ID and profiles. Veil Lite shows a notification when a new release is available. You choose when to download and install it.

</details>

## Performance

- You can **browse servers at startup**. The network core launches when you connect.
- To keep **large lists** responsive, the interface reuses rows as you scroll. Selecting a server while disconnected updates only the previous and new rows. Routine profile saves run in the background.
- **Minimizing the window** pauses the wave animation and the on-screen timer. Your connection stays active.
- You control when to **refresh subscriptions and check latency**. The client does not contact external services to check your IP, country or speed.

## RUS mode

**Experimental and off by default.** Open **Settings → Tunnel**, turn on **RUS** and click **Save**. A RUS indicator appears beside the selected server.

For example, you can reach Gosuslugi, the Federal Tax Service or Russian Railways through your internet provider while keeping the VPN on for other sites. Veil Lite routes a connection directly if either the destination domain or IP matches its built-in lists. Your own rules take priority. RUS requires no additional downloads.

| [Domains](Windows/Rus/DOMAINS.md) | [IPv4 and IPv6 networks](Windows/Rus/NETWORKS.md) |
| :--- | :--- |
| 26,397 names and 8 top-level domains, including `.ru` and `.рф` | 23,361 subnets based on [DB-IP](https://db-ip.com/) data |

> [!IMPORTANT]
> Sites you reach directly see **your actual public IP address**. RUS does not give you a Russian IP address when you are abroad. Shared IP addresses and changes to network infrastructure can cause routing errors.

| Tunnel and RUS | Custom rules |
| :---: | :---: |
| [![RUS toggle and notice about direct connections](docs/images/rus-en.png)](docs/images/rus-en.png) | [![Choosing a default route and adding custom rules](docs/images/rules-en.png)](docs/images/rules-en.png) |

## Building from source

You need Windows x64, PowerShell 7, .NET SDK 10 and the [Rust build tools for the network core](Core/README.md#сборка). For the GNU toolchain, add MinGW-w64 to `PATH`. Run the following command from the repository root.

```powershell
./Windows/Tools/Build.ps1
```

The [build script](Windows/Tools/Build.ps1) compiles the core with locked dependencies, verifies the Wintun 0.14.1 archive and DLL using SHA-256, embeds the core hash in the service, runs the tests and creates a ZIP in `Windows/artifacts`. The first build needs access to the Cargo and NuGet registries and wintun.net. Once the dependencies are cached and the Wintun archive is available locally, you can add `-Offline`.

<details>
<summary>How the client detects a new release</summary>

Before building, set the version in [Veil.csproj](Windows/Veil.csproj). Publish a [GitHub release](https://github.com/duxl3ss/Veil-Lite/releases) with a matching tag such as `v1.2.3`. Name the archive `Veil-Lite-win-x64.zip` so the Download button always points to the latest stable build. The client skips drafts, pre-releases and individual commits.

</details>

## Credits and license

**Veil Lite interface** · `designed by duxl3ss`

When distributing an app that uses this fork’s original design, preserve the exact credit `designed by duxl3ss` in a bottom corner of Settings. This also applies to AI-assisted adaptations. See the [design attribution terms](LICENSE-DESIGN.md) under [GNU GPLv3](LICENSE), sections 7(b) and 7(c), for the scope and conditions.

This Windows fork builds on [Veil for macOS at df5f683](https://github.com/The-Veil-Foundation/veil-macos/tree/df5f683b681a9ba61579112d348174cb6f5ae51b) and [veil-core v0.2.7](https://github.com/The-Veil-Foundation/veil-core/tree/93a137bef98665df8a66601a3e17f1671ba08eac), which is based on [ryNet](https://github.com/yzewe/ryNet). The original Xcode project and server-side update handler remain available in the Git history. Veil Lite is an independent project with no official affiliation with The Veil Foundation.

[License](LICENSE) · [Third-party components](THIRD_PARTY_LICENSES.txt) · [Trademarks](TRADEMARKS.md)
