# SVG Server Monitor

Standalone, zero-dependency Windows Server & Workstation monitoring software (`SVGServerMonitor.exe` + `SVGServerMonitor-Setup.exe`).

## Outputs (`dist/`)
- **`SVGServerMonitor-Setup.exe`**: GUI installer wizard (also supports `/S` silent install and `/U` silent uninstall).
  - Installs to `C:\Program Files\SVG Server Monitor\`
  - Saves per-server config to `C:\ProgramData\SVG Server Monitor\config.json` (upgrades never overwrite config; auto-imports legacy `C:\Scripts\ServiceMonitor\services-config.json` if present)
  - Registers in **Apps & Features / Programs and Features** with full uninstall support (`SVGServerMonitor.exe --uninstall`)
  - Optional Desktop shortcut, Start Menu shortcuts, and Tray Auto-Start (`--minimized`)
- **`SVGServerMonitor.exe`**: Portable / standalone binary (no Python or extra runtime required — uses built-in Windows .NET Framework 4.x).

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
- `--portable`: Store `config.json` beside `SVGServerMonitor.exe`
- `--uninstall` (`--silent`): Uninstall software

## Rebuild (`%~dp0`)
Run `build.bat` on any Windows machine with .NET Framework 4.x.
