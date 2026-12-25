# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.1.0] - 2026-12-25

Initial cross-platform MVP release built with .NET 10 and Avalonia 12.

### Added

- Cross-platform `.NET 10` solution (`RootModuleVault.slnx`) with `RootModuleVault.Core`, Avalonia `12.2.2` desktop app (`RootModuleVault.Desktop`), and xUnit test suite (`RootModuleVault.Core.Tests`).
- ADB client with device list, shell (prefer-root), push/pull, reboot, wait-for-device, and session command log.
- ADB discovery: configurable path in Settings, bundled `platform-tools` next to the app, then system `adb` on `PATH`.
- Root manager adapters for Magisk, KernelSU, and APatch (daemon-based detect; list/install/remove/disable).
- Multi-manager selection: ambiguous daemons require user override (no silent Magisk preference).
- Module listing with state: enabled/disabled, pending remove/update, author, `versionCode`, `updateJson` host, and source metadata.
- Library zip acquisition: prefer original via `updateJson` -> `zipUrl` when id/version match; else reconstruct from `/data/adb/modules/<id>/`.
- `ModuleZipParser` / `ModulePropParser` / `ModuleVersionComparer` / `ModuleSourceResolver` for module metadata, update checks, and backup comparisons.
- Module card banners from `module.prop` `banner=` (local file or https URL) and `webuiIcon=` fallback, cached under `<AppData>/RootModuleVault/cache/banners/` and beside library zips as `modules/<id>.banner.*`.
- `LibraryStore`: named libraries with `manifest.json` (`schemaVersion`, origin, SHA-256, state) + `modules/<id>.zip`, library deletion, and single-module zip updates.
- Staged restore engine: batch sizes 1 / 3 / all; reboot checkpoints; verify-by-relist; re-apply disabled state.
- Remove-all with confirmation and mandatory reboot-before-restore.
- KernelSU metamodule handling:
  - Detect metamodules (`metamodule=` in `module.prop`, `metainstall.sh` / `metamount.sh`).
  - Flag `RequiresRebootBeforeNextInstall` and warn in UI before install/restore.
  - On "A metamodule with custom installer is active" / pending block: reboot then retry.
  - After installing a metamodule: force reboot before further installs.
  - Batch order: metamodules -> Zygisk providers -> dependents.
- LSPosed / module extras backup (`DeviceExtrasBackup`):
  - `/data/adb/lspd` -> `extras/lspd.zip` (enabled modules + app scopes in `modules_config.db`).
  - Fallback to `/data/adb/ksu-migrate/lspd.tar.applied` when live `lspd` is missing.
  - Companion dirs `/data/adb/<moduleId>/` -> `extras/module-data/<id>/`.
  - Restore extras after staged module restore, then optional reboot.
- OS-appropriate user data directory (`%AppData%\RootModuleVault\` on Windows, `${XDG_CONFIG_HOME:-~/.config}/RootModuleVault/` on Linux) with one-time migration from Documents.
- Avalonia desktop UI: device header, installed and library lists with banner thumbnails, bulk actions, Settings, staged restore, destructive confirms, tooltips, and right-click context menus (installed: Enable/Disable + Remove; library: Install).
- Collapsible bottom live ADB console using a read-only Avalonia `TextBox` with 500-line memory cap, pending flood throttle, no undo/scrollback history, auto-scroll, and copy/select-all context menu.
- Custom app icon (`Assets/app.ico` / `app-icon.png`) for window and application icon.
- Cross-platform helper script `scripts/build.sh` (`build`, `test`, `run`, `-c Debug|Release`) and `scripts/spike-pack-module.ps1`.
- Unit tests (`RootModuleVault.Core.Tests`): prop parsing, installer probe/metamodule detection, restore batching, library load/update/delete, `AppPaths`, ADB discovery, banner/source/version resolution, `updateJson` fetcher, live log batching, and thread-safe `AdbCommandLog`.
- GitHub Actions CI workflow (build + test on Linux and Windows) and release workflow (publish self-contained `linux-x64` and `win-x64` single-file archives with SHA-256 checksums and attach to GitHub Releases on `v*` tags).

### Fixed

- Thread-safety hardening in `AdbCommandLog` (`_liveSync` locking, disposed timer guard, synchronous flush context check).
- KernelSU mid-batch "metamodule installation blocked" no longer aborts the whole restore without reboot/retry.
- Zygisk-dependent modules (e.g. HMA-OSS) install after Zygisk providers have rebooted into place.
- Listing/adapters no longer assume Magisk when multiple managers share `/data/adb/modules`.

### Planning (meta branch)

- Folded plan-review amendments into `.meta/specs/001-mvp/{spec,plan,tasks}.md`, `plans/mvp.md`, constitution, and README index (zip reconstruction, state, reboot semantics, `updateJson` original path, daemon multi-manager).
- Issue [#1](https://github.com/Jon2G/RootModuleVault/issues/1) comment noting spec amendments.

[Unreleased]: https://github.com/Jon2G/RootModuleVault/compare/v0.1.0...HEAD
[0.1.0]: https://github.com/Jon2G/RootModuleVault/releases/tag/v0.1.0
