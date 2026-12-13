# DomaiNation v1.0.1 Release Notes (2026-12-13)

Security hardening, updater resilience, pagination, and UX stability fixes.

## Security
- Prevented plaintext API and Tunnel tokens from appearing in clipboard toast previews via dedicated masked secret copy commands (`CopySecretTextCommand` / `CopySensitiveTextAsync`).
- Passed local `cloudflared.exe` tunnel tokens via `TUNNEL_TOKEN` environment variable instead of `--token` CLI arguments so secrets are never exposed in Windows process command lines.
- Sanitized GitHub release asset filenames against path traversal and blocked replacing `dotnet.exe` during development host runs.

## Fixed
- Fixed race condition and potential `ObjectDisposedException` / `InvalidOperationException` in `LocalCloudflaredRunner` on process stop or launch failure.
- Cleared per-zone state on domain switching and guarded Single Redirect Rules saves against stale cross-domain overwrites when loading fails.
- Dedicated a separate 10-minute `HttpClient` for the SHA-256 self-updater, prioritized paired asset + `.sha256` release artifacts, staged downloads via `.part` files, and added a 15-attempt retry loop to `apply-update.ps1`.
- Made 15-second temporary API token reveal non-blocking using a cancellable timer so users can hide or switch tokens immediately.
- Honored Save File Dialog cancellation during DNS/Log exports instead of silently writing fallback files to `./data/exports/`.
- Added URL scheme validation and 30-URL batching for Cloudflare custom cache purges.
- Verified replacement Cloudflare API tokens before mutating in-memory account records during account edits.
- Rolled back `ToggleSwitch` UI state on failed SSL, Bot Fight Mode, or Redirect Rule updates, and warned on non-CNAME conflicts during Tunnel Public Hostname DNS sync.
- Closed open modals automatically on navigation, auto-focused Command Palette (`Ctrl+K`), and validated restored window positions against active monitors (`Screens.All`).
- Added structured `data` payload serialization for `SRV`, `CAA`, `HTTPS`, and `SVCB` DNS records, pagination for `/accounts`, IP Access Rules, Tunnels, Teamnet routes, and Access Applications, plus per-request `AppSettings.ApiTimeoutSeconds` timeout enforcement.

## Changed
- Cached `SolidColorBrush` instances in `UiConverters`, added automatic 5 MB log file rotation (`domaination.log.1`), synchronized window-state file access via `_ioLock`, and implemented `IDisposable` cleanup on `MainWindowViewModel`.
- Improved DNS Propagation status badges (`OK` / `FAIL` with semantic colors), `HTTPS`/`SVCB` DNS filter pills, and API Token Guide requirement color coding.
- Synchronized `README.md` portable archive naming (`DomaiNation-v1.0.1-win-x64-portable.zip`) and `AGENTS.md` UI architecture notes.
