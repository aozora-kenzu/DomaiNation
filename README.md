<div align="center">

<img src="src/DomaiNation.App/Assets/appicon.png" alt="DomaiNation Logo" width="96" height="96" />

<h1>DomaiNation v1 (v1.0.2)</h1>

<p><strong>Native Portable Windows Cloudflare Multi-Account, DNS &amp; Zero Trust Manager</strong><br />
Built with <strong>.NET 10</strong> + <strong>Avalonia UI 12</strong> &middot; Zero Edge / WebView2 Overhead &middot; Styled with Zed-Inspired Dark Dock UI &amp; Ioskeley Mono</p>

<p>
  <a href="https://github.com/aozora-kenzu/DomaiNation/actions/workflows/ci.yml"><img src="https://badges.botsec.dev/github/actions/workflow/status/aozora-kenzu/DomaiNation/ci.yml?logo=githubactions&amp;logoColor=white" alt="CI" /></a>
  <a href="https://github.com/aozora-kenzu/DomaiNation/actions/workflows/release.yml"><img src="https://badges.botsec.dev/github/actions/workflow/status/aozora-kenzu/DomaiNation/release.yml?logo=githubactions&amp;label=release&amp;logoColor=white" alt="Release build" /></a>
  <a href="https://github.com/aozora-kenzu/DomaiNation/releases"><img src="https://badges.botsec.dev/github/v/release/aozora-kenzu/DomaiNation?logo=github&amp;logoColor=white" alt="Release" /></a>
  <a href="https://github.com/aozora-kenzu/DomaiNation/commits/main"><img src="https://badges.botsec.dev/github/last-commit/aozora-kenzu/DomaiNation?logo=github&amp;logoColor=white" alt="Last commit" /></a>
</p>

<p>
  <a href="LICENSE"><img src="https://badges.botsec.dev/github/license/aozora-kenzu/DomaiNation?logo=github&amp;logoColor=white" alt="License" /></a>
  <a href="https://github.com/aozora-kenzu/DomaiNation/releases"><img src="https://badges.botsec.dev/github/downloads/aozora-kenzu/DomaiNation/total?logo=github&amp;logoColor=white" alt="Total downloads" /></a>
  <img src="https://badges.botsec.dev/badge/Windows-10%2F11-0078D4" alt="Windows 10/11" />
  <img src="https://badges.botsec.dev/badge/.NET-10-512BD4?logo=dotnet&amp;logoColor=white" alt=".NET 10" />
  <img src="https://badges.botsec.dev/badge/Avalonia-12.2-3fb950?logo=avaloniaui&amp;logoColor=white" alt="Avalonia 12.2" />
</p>

<p>
  <a href="https://t.me/AozoraKZ"><img src="https://badges.botsec.dev/badge/Telegram-2CA5E0?logo=telegram&amp;logoColor=white" alt="Telegram" /></a>
  <a href="mailto:aozora@botsec.dev"><img src="https://badges.botsec.dev/badge/Email-D14836?logo=gmail&amp;logoColor=white" alt="Email" /></a>
  <a href="https://botsec.dev"><img src="https://badges.botsec.dev/badge/Website-58a6ff?logo=googlechrome&amp;logoColor=white" alt="Website" /></a>
</p>

<br />

<img src="docs/screenshots/overview.png" alt="DomaiNation v1 Main Workspace" width="900" />

</div>

---

## Overview

**DomaiNation v1** is a fast, portable Windows desktop application built for managing multiple **Cloudflare** accounts from one clean, high-craft workspace without OS registry or browser bloat. Compiled natively on **.NET 10** and **Avalonia UI 12**, it delivers a responsive Zed-inspired dark dock workspace with zero embedded browser (no WebView2 overhead).

Authenticate securely using scoped **Cloudflare API Tokens** encrypted locally via Windows DPAPI, switch accounts and domains effortlessly from the topbar pickers or Command Palette (`Ctrl+K`), manage DNS records, SSL/TLS, Caching, Security/WAF, Single Redirect Rules, and operate **Cloudflare Zero Trust Tunnels (`cloudflared`)** directly from a single portable executable (`DomaiNation.exe`).

---

## Screenshots

| Workspace Overview (`Overview`) | All Domains (`All Domains`) |
| :---: | :---: |
| <img src="docs/screenshots/overview.png" alt="Workspace Overview" /> | <img src="docs/screenshots/domains.png" alt="All Domains" /> |
| **DNS Records (`DNS Records`)** | **Zero Trust & Tunnels (`Zero Trust`)** |
| <img src="docs/screenshots/dns.png" alt="DNS Records" /> | <img src="docs/screenshots/zerotrust.png" alt="Zero Trust & Tunnels" /> |
| **Cloudflare Accounts (`Accounts`)** | **API Token Guide (`API Token Guide`)** |
| <img src="docs/screenshots/accounts.png" alt="Cloudflare Accounts" /> | <img src="docs/screenshots/token-guide.png" alt="API Token Guide" /> |
| **Live Logs & Audit (`Live Logs`)** | **Settings & About (`Settings & About`)** |
| <img src="docs/screenshots/logs.png" alt="Live Logs & Audit" /> | <img src="docs/screenshots/settings.png" alt="Settings & About" /> |

---

## Highlights

- **Zed Dock Workspace & Ioskeley Mono Typography**
  Collapsible left Explorer tree sidebar (`Ctrl+B`), topbar Account & Domain Switchers (including a light-dismiss searchable Domain Picker `Popup`), global Command Palette (`Ctrl+K`), docked right-hand Inspector panel, collapsible bottom Live Logs drawer, 47 locally embedded Hugeicons (Stroke Rounded, 1.5px) rendered via `HugeIcon`, custom dark modals (zero OS `MessageBox`), and persistent window geometry & Maximized state restoration.
- **Multi-Account DPAPI Token Vault & Built-In Token Guide**
  Scoped Bearer API Token authentication (zero Global API Key dependency) with automatic token verification (`/user/tokens/verify`, plus account-owned fallback), automatic Cloudflare Account & Zone discovery, masked token previews (`cf_••••••••xxxx`), 15-second temporary reveal, and a 12-role **API Token Guide** aligned with Cloudflare REST API v4 permissions.
- **Full DNS, SSL/TLS, Caching, WAF & Single Redirects Control**
  Manage `A`, `AAAA`, `CNAME`, `TXT`, `MX`, `NS`, `SRV`, `CAA`, `PTR`, `HTTPS`, and `SVCB` records with instant Orange/Grey Cloud proxy toggling and BIND/JSON export & import; configure SSL modes (`Off`, `Flexible`, `Full`, `Full (Strict)`), Always Use HTTPS, Automatic HTTPS Rewrites, Min TLS, Edge Certificates, Development Mode, Purge Everything/Custom URLs, Under Attack Mode, Security Level, Bot Fight Mode, IP Access Rules, and Single Redirect Rules (`www <-> root` presets) plus DoH DNS Propagation checks.
- **Cloudflare Zero Trust Tunnels (`cloudflared`) & Integrated Local Runner**
  List, create, and delete Cloudflare Tunnels (`cfd_tunnel`), configure Public Hostnames (Ingress rules with automatic proxied `CNAME` DNS sync), manage Private Network CIDR routes (`teamnet`), inspect Zero Trust Access Applications, generate multi-OS install commands, and run/stop local `cloudflared.exe` processes directly with live log streaming.
- **Smart Secret-Masked Logs & Portable Self-Updater**
  Full-page searchable `Logs` workspace with level filters (`INFO`, `OK`, `WARN`, `ERROR`, `CMD`), automatic redaction of Bearer tokens and `--token` CLI arguments across UI and log files, and fail-closed SHA-256 verified portable self-update & restart targeting [`aozora-kenzu/DomaiNation`](https://github.com/aozora-kenzu/DomaiNation).

---

## Supported Capabilities

| Category | Included Features & Cloudflare APIs |
| :--- | :--- |
| **Multi-Account Tokens** | Scoped Bearer Auth, User & Account-Owned Token verification, multi-account switcher, DPAPI encryption (`CurrentUser`), token reveal/copy, built-in API Token Guide |
| **Domains & Zones** | Unified cross-account domain list, status/account filters, Add Domain modal, Nameserver copy & activation check, Zone Summary quick actions |
| **DNS Records** | Full CRUD (`A`, `AAAA`, `CNAME`, `TXT`, `MX`, `NS`, `SRV`, `CAA`, `PTR`, `HTTPS`, `SVCB`), Orange/Grey Cloud proxy toggle, Auto/custom TTL, priority, comments, BIND (`.txt`) & JSON export/import |
| **SSL/TLS & Caching** | `Off` / `Flexible` / `Full` / `Full (Strict)` SSL modes, Always Use HTTPS, Automatic HTTPS Rewrites, Min TLS Version, Universal SSL & Edge Certificates, Development Mode, Purge Everything & Purge by URLs |
| **Security & WAF** | I'm Under Attack Mode (`under_attack`), Security Level selector, Bot Fight Mode (`bot_management`), IP Access Rules (`block`, `whitelist`, `managed_challenge`, `js_challenge`) |
| **Rules & Diagnostics** | Single Redirect Rules (`http_request_dynamic_redirect`) with `www -> root` & `root -> www` presets + DNS Propagation Checker via DoH (Cloudflare `1.1.1.1`, Google `8.8.8.8`, Quad9 `9.9.9.9`) & Local OS resolver |
| **Zero Trust & Tunnels** | Remote Cloudflare Tunnels (`cfd_tunnel`), Public Hostnames + auto-synced `CNAME`, Private Network CIDR routes (`teamnet`), Access Applications viewer, local `cloudflared.exe` runner |

---

## Portable Setup & Directory Layout

Download either the standalone `DomaiNation.exe` or the portable `DomaiNation-v1.0.2-win-x64-portable.zip` archive from the [Releases](https://github.com/aozora-kenzu/DomaiNation/releases) page (verified via `DomaiNation.exe.sha256`) and place `DomaiNation.exe` in any writable folder (e.g., `D:\Tools\DomaiNation\`).

All configuration, encrypted tokens, caches, exports, updates, and logs are stored strictly inside the portable `data/` directory alongside `DomaiNation.exe` — with **zero** Windows Registry writes and **zero** `%AppData%` footprint:

```text
DomaiNation/
├── DomaiNation.exe
└── data/
    ├── accounts.json          # DPAPI-encrypted Cloudflare API Tokens & account metadata
    ├── zones-cache.json       # Unified cached zones across accounts
    ├── settings.json          # Portable preferences & cloudflared.exe path
    ├── window-state.json      # Persisted size, position, Maximized & drawer state
    ├── bin/
    │   └── cloudflared.exe    # Optional local cloudflared binary (auto-detected)
    ├── exports/               # Exported BIND, JSON, and log files
    ├── logs/
    │   └── domaination.log    # Token-sanitized activity & cloudflared logs
    └── updates/               # Staged SHA-256 verified updates
```

---

## Build, Test & Publish from Source

### Prerequisites
- [Windows 10 / 11 (x64)](https://www.microsoft.com/windows)
- [.NET 10 SDK](https://dotnet.microsoft.com/download)

### Quick Build & Test (`build.bat`)
Runs Release unit tests and publishes a self-contained single-file executable to `dist\win-x64\DomaiNation.exe` (with `.sha256` checksum):
```bat
build.bat
```
Optional flags:
- `build.bat --no-pause` — skip the final `pause` prompt for CI or automated terminal runs

### Manual Commands
```powershell
dotnet test DomaiNation.slnx --configuration Release
dotnet build src\DomaiNation.App\DomaiNation.App.csproj -c Release
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
```

---

## Solution Architecture

```text
DomaiNation/
├── .github/workflows/         # Automated CI (ci.yml) & tag-triggered GitHub Releases (release.yml)
├── build.bat                  # One-click Release test + portable single-file build wrapper
├── src/
│   ├── DomaiNation.Core/      # Pure .NET 10 services: Cloudflare REST v4, DPAPI Vault, Storage, BIND, DoH, cloudflared Runner, Updater
│   └── DomaiNation.App/       # Avalonia UI 12 MVVM app, Zed theme resources, bundled Ioskeley Mono, HugeIcon & 47 Hugeicons SVGs
├── tests/
│   └── DomaiNation.Core.Tests/# Offline xUnit verification suite (35 tests: DPAPI, masking, storage, API, SRV/CAA, tunnel CNAME sync, BIND, runner, updater)
└── scripts/
    ├── generate-icon.ps1      # Programmatic multi-size icon.ico & appicon.png generator
    └── publish.ps1            # Single-file win-x64 release publisher + SHA-256 generator
```

---

## Support & Links

- **Developer:** Aozora Kenzu
- **Organization:** AKZ Team
- **Email:** [aozora@botsec.dev](mailto:aozora@botsec.dev)
- **Website:** [https://botsec.dev](https://botsec.dev)
- **Telegram:** [@AozoraKZ](https://t.me/AozoraKZ)
- **Repository:** [aozora-kenzu/DomaiNation](https://github.com/aozora-kenzu/DomaiNation)

---

## License

This project is licensed under the **MIT License** — see the [LICENSE](LICENSE) file for full details.
