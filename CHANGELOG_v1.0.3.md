# DomaiNation v1.0.3 Release Notes (2026-12-21)

Tunnel originRequest preservation, CNAME conflict guard, and BIND SRV fix.

## Fixed
- Preserved full `originRequest` settings (`httpHostHeader`, `originServerName`, and additional Cloudflare `originRequest` properties) when editing Cloudflare Tunnel Public Hostnames instead of dropping fields other than `noTLSVerify`.
- Prevented Tunnel DNS auto-sync from silently overwriting existing `CNAME` records that point to other services; `TunnelDnsSyncService` now reports a CNAME conflict and prompts for explicit takeover confirmation before overwriting.
- Fixed BIND zone export and import (`DnsBindParser`) to preserve and validate `SRV` record priority (`<priority> <weight> <port> <target>`) across round-trips and skip malformed `SRV`/`MX` entries.

## Tests
- Added offline xUnit regression tests for `originRequest` round-trip preservation, external CNAME conflict/takeover handling, and BIND `SRV` priority round-trip validation (39/39 tests passing).
