# Changelog

All notable changes to **DomaiNation** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.0.0] - 2026-12-13
Initial portable Windows release for Cloudflare Multi-Account management.

### Added
- Portable single-file Windows desktop application built on .NET 10 and Avalonia UI 12 (Zero WebView2).
- Zed.dev dark-mode high-craft desktop shell with frameless integrated titlebar, collapsible Explorer sidebar (`Ctrl+B`), topbar Account & light-dismiss Domain Picker `Popup`, Command Palette (`Ctrl+K`), centered page loading spinner, docked Inspector panel, and collapsible Live Logs drawer.
- Multi-account Cloudflare API Token manager with automatic token verification (`GET /user/tokens/verify` + account-owned fallback), automatic account/zone discovery, masked token previews, temporary 15s reveal, instant account switching, and 12-role **API Token Guide**.
- Unified Domains/Zones overview with multi-account & status filters, Add Domain modal, Nameservers copy/activation checks, and compact `26x26` HugeIcon action buttons with tooltips across all data tables.
- Full DNS Records manager (`A`, `AAAA`, `CNAME`, `TXT`, `MX`, `NS`, `SRV`, `CAA`, `PTR`, `HTTPS`, `SVCB`) with inline Proxied/DNS Only toggle, TTL/Priority/Comment editing, clean ellipsis truncation for long values, and BIND/JSON export & import.
- SSL/TLS encryption mode selector (`Off`, `Flexible`, `Full`, `Full (Strict)`), Always Use HTTPS, Automatic HTTPS Rewrites, Minimum TLS Version, and Universal SSL/Edge Certificates viewer.
- Caching & Purge controls including Development Mode toggle, Purge Everything (with custom confirmation modal), and Purge by Custom URLs.
- Security & WAF controls featuring Under Attack Mode, Security Level selector, Bot Fight Mode, and IP Access Rules CRUD.
- Single Redirect Rules editor with `www -> root` and `root -> www` presets, actionable HTTP 403 token permission hints, and multi-resolver DNS Propagation Checker (DoH Cloudflare/Google/Quad9 + Local OS).
- Cloudflare Zero Trust & Tunnels manager (`cfd_tunnel`) with Public Hostnames (Ingress + auto-synced proxied CNAME), Private Network CIDR routes (`teamnet`), multi-OS install commands, Access Applications overview, and integrated local `cloudflared.exe` process runner with live log streaming.
- Offline-portable `Ioskeley Mono` typography, 47 locally embedded Hugeicons (Stroke Rounded, 1.5px) rendered via `HugeIcon`, custom generated application icon, window state persistence (including Maximized restoration), and SHA-256 verified GitHub Releases self-updater.

### Security
- Encrypted all Cloudflare API Tokens locally at rest in `./data/accounts.json` using Windows DPAPI (`CurrentUser` scope) with zero Windows Registry or `%AppData%` dependency.
- Automatic secret redaction for Bearer tokens and `--token` CLI arguments across UI logs and persisted `./data/logs/domaination.log`.
