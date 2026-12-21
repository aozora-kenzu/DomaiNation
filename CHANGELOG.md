# Changelog

All notable changes to **DomaiNation** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.0.3] - 2026-12-21
Tunnel originRequest preservation, CNAME conflict guard, and BIND SRV fix.

### Fixed
- Preserved full `originRequest` settings (`httpHostHeader`, `originServerName`, and additional Cloudflare `originRequest` properties) when editing Cloudflare Tunnel Public Hostnames instead of dropping fields other than `noTLSVerify`.
- Prevented Tunnel DNS auto-sync from silently overwriting existing `CNAME` records that point to other services; `TunnelDnsSyncService` now reports a CNAME conflict and prompts for explicit takeover confirmation before overwriting.
- Fixed BIND zone export and import (`DnsBindParser`) to preserve and validate `SRV` record priority (`<priority> <weight> <port> <target>`) across round-trips and skip malformed `SRV`/`MX` entries.

## [1.0.2] - 2026-12-14
Structured DNS response mapping, domain persistence, and tunnel CNAME cleanup.

### Fixed
- Restored structured DNS record `Content` and `SRV` priority from Cloudflare API `data` payloads (`SRV`, `CAA`, `HTTPS`, `SVCB`) when mapping responses in `CloudflareApiClient`.
- Cleared `Settings.LastSelectedZoneId` when `ActiveZone` becomes `null` (`Clear Active`) so cleared domains are not automatically reselected on restart.
- Cleaned up DomaiNation-managed tunnel DNS `CNAME` records when deleting or renaming Cloudflare Tunnel Public Hostnames, reporting DNS sync errors as non-fatal partial failures.

## [1.0.1] - 2026-12-13
Security hardening, updater resilience, pagination, and UX stability fixes.

### Security
- Prevented plaintext API and Tunnel tokens from appearing in clipboard toast previews by introducing masked secret copy handling (`CopySecretTextCommand` / `CopySensitiveTextAsync`).
- Passed local `cloudflared.exe` tunnel tokens via `TUNNEL_TOKEN` environment variable instead of `--token` CLI arguments so secrets are not exposed in Windows process command lines.
- Sanitized GitHub release asset filenames against path traversal and blocked replacing `dotnet.exe` when running in development host mode.

### Fixed
- Fixed race condition and potential `ObjectDisposedException` / `InvalidOperationException` in `LocalCloudflaredRunner` when stopping or failing to launch `cloudflared.exe`.
- Cleared per-zone state when switching active domains and added a load-state guard before saving Single Redirect Rules to prevent stale cross-domain overwrites.
- Separated the self-updater `HttpClient` with a 10-minute timeout, prioritized paired asset + `.sha256` release artifacts, staged downloads via `.part` files, and added a 15-attempt retry loop to `apply-update.ps1`.
- Made temporary API token reveal non-blocking (15s `CancellationTokenSource` timer) so users can hide or switch tokens immediately.
- Honored Save File Dialog cancellation during DNS/Log exports instead of silently writing fallback files to `./data/exports/`.
- Validated and chunked custom cache purge URLs into 30-URL batches per Cloudflare API limits.
- Verified replacement Cloudflare API tokens before mutating in-memory account records when editing accounts.
- Rolled back `ToggleSwitch` UI state on failed SSL, Bot Fight Mode, or Redirect Rule updates, and warned on non-CNAME conflicts during Tunnel Public Hostname DNS sync.
- Closed active modals automatically on route navigation (e.g., `Token Guide ->`), auto-focused Command Palette search on `Ctrl+K`, and validated restored window coordinates against active monitors (`Screens.All`).
- Added structured `data` payload serialization for `SRV`, `CAA`, `HTTPS`, and `SVCB` DNS records, pagination for `/accounts`, IP Access Rules, Tunnels, Teamnet routes, and Access Applications, and enforced `AppSettings.ApiTimeoutSeconds` per request.

### Changed
- Cached `SolidColorBrush` instances in `UiConverters`, added automatic 5 MB log file rotation (`domaination.log.1`), synchronized window-state file access via `_ioLock`, and implemented `IDisposable` cleanup on `MainWindowViewModel`.
- Improved DNS Propagation status badges (`OK` / `FAIL` with semantic colors), `HTTPS`/`SVCB` DNS filter pills, and API Token Guide requirement color coding.
- Synchronized `README.md` portable archive naming (`DomaiNation-v1.0.1-win-x64-portable.zip`) and `AGENTS.md` UI architecture notes.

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
