# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- Bottom ADB console (AvaloniaEdit, same live-log strategy as Plattools): 500-line memory cap, pending flood throttle, no undo/scrollback history; collapsible panel under the main tabs.
- Desktop tooltips on toolbar buttons/combos; right-click module menus (installed: Enable/Disable + Remove; library: Install) plus card hover tooltips.

### Changed

- Migrated `RootModuleVault.Desktop` from Avalonia 12 to standard .NET 10 WPF (`net10.0-windows`) with the built-in Fluent theme (`ThemeMode="System"`) and a built-in read-only WPF `TextBox` ADB console (zero third-party UI dependencies).
- Removed the ADB log tab; commands stream live into the bottom console instead of a capped ListBox snapshot.
- Module card banners from `module.prop` `banner=` (local file or https URL, e.g. Meow Zygisk / ReZygisk) and `webuiIcon=` fallback; cached under `%AppData%\RootModuleVault\cache\banners\` and beside library zips as `modules/<id>.banner.*`.
- Installed and library list UI shows the resolved banner thumbnail next to each module card.
- .NET 10 solution scaffold: `RootModuleVault.Core`, Avalonia desktop (`RootModuleVault.Desktop`), xUnit tests (`RootModuleVault.Core.Tests`).
- ADB client with device list, shell (prefer-root), push/pull, reboot, wait-for-device, and session command log.
- ADB discovery: bundled `platform-tools` first, then system `adb` on `PATH`.
- Root manager adapters for Magisk, KernelSU, and APatch (daemon-based detect; list/install/remove/disable).
- Multi-manager selection: ambiguous daemons require user override (no silent Magisk preference).
- Module listing with state: enabled/disabled, pending remove/update, author, versionCode, `updateJson` host.
- Library zip acquisition: prefer original via `updateJson` → `zipUrl` when id/version match; else reconstruct from `/data/adb/modules/<id>/`.
- `ModuleZipParser` / `ModulePropParser` for cards (banner, prop fields, size, source).
- `LibraryStore`: named libraries with `manifest.json` (`schemaVersion`, origin, SHA-256, state) + `modules/<id>.zip`.
- Staged restore engine: batch sizes 1 / 3 / all; reboot checkpoints; verify-by-relist; re-apply disabled state.
- Remove-all with confirmation and mandatory reboot-before-restore.
- KernelSU metamodule handling:
  - Detect metamodules (`metamodule=` in `module.prop`, `metainstall.sh` / `metamount.sh`).
  - Flag `RequiresRebootBeforeNextInstall` and warn in UI before install/restore.
  - On “A metamodule with custom installer is active” / pending block: reboot then retry.
  - After installing a metamodule: force reboot before further installs.
  - Batch order: metamodules → Zygisk providers → dependents.
- LSPosed / module extras backup (`DeviceExtrasBackup`):
  - `/data/adb/lspd` → `extras/lspd.zip` (enabled modules + app scopes in `modules_config.db`).
  - Fallback to `/data/adb/ksu-migrate/lspd.tar.applied` when live `lspd` is missing.
  - Companion dirs `/data/adb/<moduleId>/` → `extras/module-data/<id>/`.
  - Restore extras after staged module restore, then optional reboot.
- User data under `%AppData%\RootModuleVault\` (`libraries\`, `logs\`); one-time migrate from Documents.
- Avalonia desktop UI: device header, installed list, library browse/install, staged restore, ADB log tab, destructive confirms.
- Custom app icon (`Assets/app.ico` / `app-icon.png`) for window and Windows application icon.
- Spike script `scripts/spike-pack-module.ps1` for one-module pack/reinstall validation.
- Unit tests: prop parsing, installer probe/metamodule detection, restore batching, library load, AppPaths, ADB discovery.
- README: build, `%AppData%` layout, project layout.

### Changed

- Default library root moved from Documents to `%AppData%\RootModuleVault\libraries`.
- Window/taskbar icon replaced Avalonia default logo with RootModuleVault vault icon.

### Fixed

- KernelSU mid-batch “metamodule installation blocked” no longer aborts the whole restore without reboot/retry.
- Zygisk-dependent modules (e.g. HMA-OSS) install after Zygisk providers have rebooted into place.
- Listing/adapters no longer assume Magisk when multiple managers share `/data/adb/modules`.

### Planning (meta branch)

- Folded plan-review amendments into `.meta/specs/001-mvp/{spec,plan,tasks}.md`, `plans/mvp.md`, constitution, and README index (zip reconstruction, state, reboot semantics, updateJson original path, daemon multi-manager).
- Issue [#1](https://github.com/Jon2G/RootModuleVault/issues/1) comment noting spec amendments.
