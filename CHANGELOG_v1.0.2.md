# DomaiNation v1.0.2 Release Notes (2026-12-14)

Structured DNS response mapping, domain persistence, and tunnel CNAME cleanup.

## Fixed
- Restored structured DNS record `Content` and `SRV` priority from Cloudflare API `data` payloads (`SRV`, `CAA`, `HTTPS`, `SVCB`) when mapping responses in `CloudflareApiClient`.
- Cleared `Settings.LastSelectedZoneId` when `ActiveZone` becomes `null` (`Clear Active`) so cleared domains are not automatically reselected on restart.
- Cleaned up DomaiNation-managed tunnel DNS `CNAME` records when deleting or renaming Cloudflare Tunnel Public Hostnames, reporting DNS sync errors as non-fatal partial failures.

## Tests
- Added offline xUnit verification for structured DNS record response mapping (`SRV`, `CAA`, `HTTPS`, `SVCB`), cleared `LastSelectedZoneId` persistence, and `TunnelDnsSyncService` CNAME lifecycle & partial-failure handling (35/35 tests passing).
