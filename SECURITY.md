# Security Policy

## Supported Versions

Current list of versions being supported with security updates.

| Version | Supported |
| ------------ | --------- |
| 2.4.2 (2.4.x)| Yes       |
| < 2.4        | No        |

## Security Hardening in v2.4.2

- **Managed Shortcut Parsing**: `ShellLinkParser` replaces `WScript.Shell` COM calls when resolving `.lnk` and `.url` files, enforcing structure bounds checks, section-scoped `.url` parsing, and UNC/NTLM and trailing-dot `WorkingDirectory` launch checks.
- **Updater Integrity**: `Updater` disables implicit auto-redirects (`AllowAutoRedirect = false`), validates each redirect hop against the exact GitHub release host allowlist, and verifies downloaded installers with streaming SHA-256 checksums.
- **Theme Archive & Vault Containment**: `ThemeCatalog` and `FenceVaultService` enforce `.fftheme` decompression byte and entry caps, canonical path-containment checks, and Windows reserved device-name protection.
- **Safe Config & Storage Persistence**: Directory migration rejects reparse points (`App.xaml.cs`), and config/layout writes use atomic temp-file replacement with transient lock retries (`ConfigStore`).

## Reporting a Vulnerability

If you find a vulnerability, please report it privately by emailing davedebugs@outlook.com instead of opening a public issue. Include the version you're running and steps to reproduce if possible.
