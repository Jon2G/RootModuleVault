# Feature Spec: RootModuleVault MVP

**Tracking**: [Jon2G/RootModuleVault#1](https://github.com/Jon2G/RootModuleVault/issues/1)  
**Agreed scope summary**: [../../plans/mvp.md](../../plans/mvp.md)

## Summary

Desktop app that manages Android root modules over ADB: detect the device and root manager, list installed modules as metadata cards, save a portable library (zips + parsed metadata), remove all modules, and restore them in staged batches (1 / 3 / all) with reboot checkpoints—including migrating the library onto another device.

## User stories

1. As a user with a rooted phone on USB, I connect so the app detects the device and which root manager is active (Magisk, KernelSU, or APatch).
2. As a user, I see installed modules as cards (banner when available, name, version, description, size, source/`updateJson` when present).
3. As a user, I save the current modules into a local library (module list + zip files + parsed card metadata) without losing that copy when I later remove modules from the device.
4. As a user, I load a previously saved library and browse its cards offline.
5. As a user, I install or remove a single module from the library/device with confirmation for removals.
6. As a user, I remove all modules from the device after confirmation; the on-disk library remains intact.
7. As a user, I run a staged restore wizard (batch size 1, 3, or all) with reboot checkpoints between batches so I can find a bad module.
8. As a user, I migrate by restoring my saved library onto another rooted device that uses a supported manager.

## Functional requirements

- Detect ADB device(s) and identify Magisk / KernelSU / APatch (or report none / unknown clearly).
- List installed modules via the active manager adapter.
- Parse module zips / `module.prop` (and banner) into card fields for display and library persistence.
- Persist and reload a library: directory of zips + JSON manifest.
- Install and remove individual modules; remove-all with confirmation.
- Staged restore: user-chosen batch size (1, 3, all); prompt/wait for reboot between batches when batching.
- Log every ADB / root-shell command used in the session.

## Non-goals (MVP)

- Mobile UI (same codebase later; not in MVP ship).
- Release packaging / signed installers (milestone 5).
- Unrooted devices or non-ADB transports.
- Building or editing module contents; third-party module marketplaces.
- Automatic cross-manager conversion of incompatible modules.

## Clarifications (locked Dec 14, 2026)

| Topic | Decision |
|-------|----------|
| Root managers | Magisk + KernelSU + APatch |
| UI platform | Avalonia desktop first |
| Library safety | Never delete library on remove-all |
| Restore batches | 1 by 1, 3 by 3, or all at once + reboot checkpoints |
| Verification | Real rooted device over ADB |

## Open points (resolve in plan / implement)

- Default on-disk library path and multi-library management.
- Exact reboot UX (prompt-only vs detect device back online).
- Priority when more than one root manager appears present.

## Acceptance (Done when)

With a rooted phone attached over ADB:

1. App lists installed modules with parsed cards for the active manager.
2. User can save and reload a library (zips + metadata).
3. User can remove-all without deleting the library copy.
4. User can restore staged (1 / 3 / all) on the same or another supported device, verified on device.

## Out of scope for acceptance

Milestone 5 packaging; mobile app; CI release pipelines.
