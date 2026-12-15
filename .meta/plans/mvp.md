# Plan: RootModuleVault MVP

Short agreed scope. Full artifacts: [../specs/001-mvp/](../specs/001-mvp/) · [constitution](../constitution.md) · [issue #1](https://github.com/Jon2G/RootModuleVault/issues/1)

## Scope (agreed Dec 14, 2026)
Desktop admin for Android root modules over ADB. Magisk + KernelSU + APatch.
- Detect device and root manager; list installed modules.
- Save a library: module list + zip files, with parsed cards (banner image, name, version, description, size, source/updateJson from module.prop).
- Remove all modules; restore staged: 1 by 1, 3 by 3, or all at once, with reboot checkpoints between batches.
- Migrate: reinstall the saved library on another device.
- Future: mobile app version from the same codebase.

## Technology
.NET + Avalonia. Desktop first (Windows/macOS/Linux), mobile later.
ADB via bundled platform-tools or system adb; root shell through the manager's su.

## Architecture sketch
- Core library: ADB client, root-manager adapters (Magisk/KernelSU/APatch install/remove/list commands), module zip parser (module.prop, banner), library store (folder + JSON manifest).
- Avalonia UI: device header, module grid with cards, library view, staged-restore wizard with batch size and reboot prompts.
- Safety: never delete the library copy on remove-all; confirm destructive actions; log every ADB command.

## Milestones
1. ADB detection + installed module list (all three managers).
2. Zip parsing + library save/load.
3. Install/remove single module; remove-all.
4. Staged restore wizard (1/3/all) with reboot checkpoints.
5. Release packaging + signed builds.

## Done when (MVP)
- With a rooted phone attached, the app lists modules with cards, saves the library, removes all, and restores staged on the same or another device, verified on device.
