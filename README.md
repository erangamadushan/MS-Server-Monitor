# MS Server Monitor

Standalone, zero-dependency Windows Server & Workstation monitoring software (`MSServerMonitor.exe` + `MSServerMonitor-Setup.exe`).

## Outputs (`dist/`)
- **`MSServerMonitor-Setup.exe`**: GUI installer wizard (also supports `/S` silent install and `/U` silent uninstall).
  - Installs to `C:\Program Files\MS Server Monitor\`
  - Saves per-server config to `C:\ProgramData\MS Server Monitor\config.json` (upgrades never overwrite config; auto-imports legacy `C:\Scripts\ServiceMonitor\services-config.json` if present)
  - Registers in **Apps & Features / Programs and Features** with full uninstall support (`MSServerMonitor.exe --uninstall`)
  - Optional Desktop shortcut, Start Menu shortcuts, and Tray Auto-Start (`--minimized`)
- **`MSServerMonitor.exe`**: Portable / standalone binary (no Python or extra runtime required — uses built-in Windows .NET Framework 4.x).

## Auto-Discovered On Any Server
- Host OS, CPU %, RAM %, Uptime, Domain/Workgroup, Local IPs
- Windows License / Activation / Evaluation grace countdown
- RDS Licensing & Grace Period (when installed)
- Local Machine Certificates (`Cert:\LocalMachine\My`) + `win-acme` renewals
- TSplus Stack (`SVCM`, `SVCW`, `SVCE`, `APSC`, `vpprnlicsvc`, `HTML5service`, `license.lic`) & TSPrint
- FRP Client (`frpc.toml` relay + all `[[proxies]]` tunnels & local listeners)
- No-IP DDNS Client (`NoipClientService` + hostnames)
- Windows Server Backup (reads Task Scheduler + Event Log safely without waking sleeping/failing drives)
- Fixed Disks + SMART Predictive Failure (`MSStorageDriver_FailurePredictStatus`)
- SQL Server (`MSSQLSERVER`, `MSSQL$*` + TCP listener ports)
- Active RDP Sessions (`WTSEnumerateSessions`), AD DS / DNS / DHCP / IIS / Print Spooler / Time / Tailscale / Defender
- Network NIC speeds (warns on 10 Mbps downgrade) + Internet probe + Dual-WAN state
- Auto-Start Services Watch (flags unexpectedly stopped `Auto` services)

## CLI Flags
- `--test` / `--cli`: Print full health report to console and exit (`0`=OK, `1`=WARN, `2`=CRIT)
- `--json`: Output JSON snapshot
- `--minimized`: Start minimized in System Tray
- `--portable`: Store `config.json` beside `MSServerMonitor.exe`
- `--uninstall` (`--silent`): Uninstall software

## Rebuild (`%~dp0`)
Run `build.bat` on any Windows machine with .NET Framework 4.x.

## Security and maintenance (v2.9.5)

- HTTP probes validate TLS certificates. Router APIs use HTTPS by default. Enable the legacy HTTP option in the router editor only when required by the device. Router portal links are configured separately.
- LAN discovery uses an explicit IPv4 CIDR or the matching local interface subnet mask. If no matching interface is found, it defaults to /24. Scans are limited to 65,536 usable addresses.
- Acronis agent matching uses the local hostname, including its short name when the API returns a fully qualified name.
- Update downloads require the matching entry in the release's SHA256SUMS.txt. The checksums detect corruption or mismatched assets. They do not replace a trusted code-signing certificate.
- Uninstall checks the registered install location and removes only the installed executable and icon. Portable copies cannot invoke the registered uninstall flow.
- Diagnostics are written to diagnostics.log beside config.json. Exception types and locations are recorded without exception messages to avoid logging credentials.
- Configuration writes use a temporary file and replacement. An unreadable configuration is backed up before defaults are saved.

## Tests

On Windows, run tests\run-tests.bat. The Windows build workflow runs the same tests on pushes and pull requests. Run build.bat to produce both executables and SHA256SUMS.txt in dist.
