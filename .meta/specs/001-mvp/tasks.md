# Tasks: RootModuleVault MVP (`001-mvp`)

Dependency order. Do not start coding until this backlog is used in an implement pass. Milestone 5 packaging is deferred.

## M0 — Solution scaffold

- [ ] T001 Create .NET solution under repo root on `main` (or feature branch): `RootModuleVault.Core`, `RootModuleVault.Desktop` (Avalonia), optional test project
- [ ] T002 Wire project references; empty DI/composition root in Desktop
- [ ] T003 Add ADB discovery helper stub (bundled tools path vs system `adb`)

## M1 — ADB + module list

- [ ] T010 Implement `AdbClient`: devices, shell, push/pull, command logging
- [ ] T011 Define `IRootManagerAdapter` + shared module DTO (id, name, version, description, paths)
- [ ] T012 MagiskAdapter: detect + list installed modules
- [ ] T013 KernelSuAdapter: detect + list installed modules
- [ ] T014 APatchAdapter: detect + list installed modules
- [ ] T015 Manager selection / multi-manager default (Magisk → KSU → APatch)
- [ ] T016 Desktop: device header + module list UI (cards can be text-only until M2 banners)
- [ ] T017 **Device verify**: connect rooted phone; list matches manager UI

## M2 — Zip parse + library

- [ ] T020 `ModuleZipParser`: `module.prop`, banner image, size, source/`updateJson`
- [ ] T021 Enrich listed modules with parsed card fields when zip/prop available
- [ ] T022 `LibraryStore`: save/load manifest JSON + zip files under named library folder
- [ ] T023 Desktop: library view (browse saved libraries, show cards)
- [ ] T024 **Device verify**: save library from device; reload offline; cards intact

## M3 — Install / remove / remove-all

- [ ] T030 Adapter install-from-zip for Magisk, KernelSU, APatch
- [ ] T031 Adapter remove single module for each manager
- [ ] T032 Remove-all with confirmation; assert library directory untouched
- [ ] T033 Desktop: install/remove actions + destructive confirms
- [ ] T034 **Device verify**: install one, remove one, remove-all; library still on disk

## M4 — Staged restore

- [ ] T040 Staged restore engine: batch sizes 1, 3, all; ordered install from library
- [ ] T041 Reboot checkpoint: prompt + poll ADB until device back (timeout/retry)
- [ ] T042 Desktop: staged-restore wizard (batch size, progress, reboot prompts)
- [ ] T043 Migrate path: restore library onto a second device (same flows)
- [ ] T044 **Device verify**: remove-all then staged restore 1/3/all; optional second device

## Deferred (not MVP ship)

- [ ] T050 Release packaging + signed builds (milestone 5)
- [ ] T051 Mobile UI from shared core
