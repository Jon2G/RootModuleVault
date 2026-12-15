# Technical Plan: RootModuleVault MVP

**Spec**: [spec.md](spec.md)  
**Backlog**: [tasks.md](tasks.md)  
**Issue**: [#1](https://github.com/Jon2G/RootModuleVault/issues/1)

## Stack

- **.NET** + **Avalonia** desktop (Windows / macOS / Linux)
- Shared **core** class library (no UI): ADB, root-manager adapters, zip/`module.prop` parser, library store
- ADB: prefer bundled platform-tools; fall back to system `adb` on `PATH`
- Root shell: manager-specific `su` / CLI as documented by Magisk, KernelSU, APatch

## Architecture

```text
Avalonia UI
  ├── DeviceHeader (serial, manager, connection state)
  ├── ModuleGrid (cards)
  ├── LibraryView (saved libraries)
  └── StagedRestoreWizard (batch size, reboot checkpoints)
        │
        ▼
Core
  ├── AdbClient (devices, shell, push/pull, log sink)
  ├── IRootManagerAdapter
  │     ├── MagiskAdapter
  │     ├── KernelSuAdapter
  │     └── APatchAdapter
  ├── ModuleZipParser (module.prop, banner, size, updateJson/source)
  └── LibraryStore (folder + JSON manifest)
```

### Adapter responsibilities

Each adapter implements: detect presence, list installed modules, install from zip path, remove by id/path, and any manager-specific prep (e.g. paths under `/data/adb/...`).

### Library store

- One library = directory containing `manifest.json` + `modules/<id>.zip` (or stable filenames keyed by id)
- Manifest holds card metadata and relative zip paths
- Remove-all on device must not touch this directory

### Safety

- Confirmation dialogs for remove, remove-all, and restore that will reboot
- Append-only or session command log for every ADB invocation
- Fail clearly if no device / no supported manager

## Milestone mapping

| Milestone | Outcome |
|-----------|---------|
| 1 | ADB detect + list modules (all three adapters) |
| 2 | Zip parse + library save/load |
| 3 | Install / remove single; remove-all |
| 4 | Staged restore wizard (1 / 3 / all) + reboot checkpoints |
| 5 (deferred) | Release packaging + signed builds |

## Open design defaults (implement unless overridden)

| Topic | Default |
|-------|---------|
| Library path | User documents / app data: `RootModuleVault/libraries/<name>/` |
| Multi-library | Multiple named folders; UI picks active library |
| Reboot UX | Prompt user to reboot; poll ADB until device returns (timeout + retry) |
| Multi-manager | Prefer Magisk if detectable, else KernelSU, else APatch; show override if ambiguous |

## Verification

Acceptance runs on a **real rooted device** over ADB (issue #1 / user choice). Prefer verifying the user’s primary manager end-to-end; smoke list/detect for the others when available.

## Non-goals this plan

Mobile UI, milestone 5 packaging, marketplace integration.
