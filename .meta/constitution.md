# RootModuleVault Constitution

## Core Principles

### I. Library copies are sacred

Remove-all and other destructive device actions must never delete or overwrite the saved library (zips + manifest) on disk. The library is the recovery path.

### II. Confirm before destroy; log every ADB command

Any action that uninstalls modules, wipes the device module set, or reboots must require an explicit user confirmation. Every ADB (and root-shell) command is logged with enough detail to reproduce what ran.

### III. Three root managers, one adapter surface

Magisk, KernelSU, and APatch are first-class. Detect which manager is present and route list/install/remove through a shared adapter interface. Prefer clear failure over silent wrong-manager commands.

### IV. Desktop first, shared core later

Ship Avalonia desktop (Windows/macOS/Linux) first. Keep domain logic (ADB, adapters, zip parse, library store) in a reusable core so a future mobile UI can share it.

### V. Plans on `meta`; code on `main`

Planning artifacts live under `.meta/` on the `meta` branch. Application source lands on `main` when implementation starts. Do not merge Spec/plan trees into `main` as product code.

## Technical constraints

- **Stack (MVP)**: .NET + Avalonia desktop; ADB via bundled platform-tools or system `adb`; root shell via the active manager’s `su`.
- **Library store**: folder of module zips + JSON manifest; cards from `module.prop`, banner image, size, and source/`updateJson` when present.
- **Verification**: MVP acceptance is verified on a real rooted device over ADB.

## Quality gates

- Destructive flows require confirmation UX and leave the on-disk library intact.
- ADB command log is available for every session that mutates the device.
- List/install/remove paths covered for Magisk, KernelSU, and APatch (device-verified for at least one manager; others exercised as available).

## Governance

Constitution supersedes ad-hoc notes. Amendments require updating this file and aligning `.meta/specs/` / `.meta/plans/mvp.md`. Linked tracking: [issue #1](https://github.com/Jon2G/RootModuleVault/issues/1).

**Version**: 1.0.0  
**Ratified**: 2026-12-14  
**Last amended**: 2026-12-14
