# DomaiNation v1.0.0 Release Notes (2026-12-13)

Initial portable Windows release for Cloudflare Multi-Account management.

## Added
- Portable single-file Windows desktop application built on .NET 10 and Avalonia UI 12 (Zero WebView2).
- Zed.dev dark-mode high-craft desktop shell with frameless integrated titlebar, collapsible Explorer sidebar (`Ctrl+B`), topbar Account & light-dismiss Domain Picker `Popup`, Command Palette (`Ctrl+K`), centered page loading spinner, docked Inspector panel, and collapsible Live Logs drawer.
- Multi-account Cloudflare API Token manager with automatic token verification (`GET /user/tokens/verify` + account-owned fallback), automatic account/zone discovery, masked token previews, temporary 15s reveal, instant account switching, and 12-role **API Token Guide**.
- Unified Domains/Zones overview with multi-account & status filters, Add Domain modal, Nameservers copy/activation checks, and compact `26x26` HugeIcon action buttons with tooltips across all data tables.
- Full DNS Records manager (`A`, `AAAA`, `CNAME`, `TXT`, `MX`, `NS`, `SRV`, `CAA`, `PTR`, `HTTPS`, `SVCB`) with inline Proxied/DNS Only toggle, TTL/Priority/Comment editing, clean ellipsis truncation for long values, and BIND/JSON export & import.
- SSL/TLS encryption settings, Caching & Purge controls (Development Mode, Purge Everything, Purge by Custom URLs), Security & WAF (Under Attack Mode, Bot Fight Mode, IP Access Rules), Single Redirect Rules with actionable HTTP 403 permission hints, and DNS Propagation Checker (DoH).
- Cloudflare Zero Trust & Tunnels (`cfd_tunnel`) with Public Hostnames (Ingress + auto CNAME), Private CIDR routes (`teamnet`), Zero Trust Access Applications summary, and integrated local `cloudflared.exe` runner with live log streaming.
- Offline-portable `Ioskeley Mono` font, 47 locally embedded Hugeicons (Stroke Rounded, 1.5px) via `HugeIcon`, custom generated app icon, window state persistence (restores Maximized state cleanly), and SHA-256 verified GitHub Releases self-updater.

## Security
- Cloudflare API Tokens are encrypted at rest via Windows DPAPI (`./data/accounts.json`) with zero Registry or `%AppData%` footprint.
- Bearer headers and `--token` arguments are automatically masked in all in-app and persisted logs.
