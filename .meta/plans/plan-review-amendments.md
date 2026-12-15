# RootModuleVault — plan review (meta branch, Dec 14, 2026)

Checked: `.meta/constitution.md`, `.meta/plans/mvp.md`, `.meta/specs/001-mvp/{spec,plan,tasks}.md`, issue #1.
Verdict: scope, safety rules, and task order are solid. Three gaps will bite during implementation if they are not decided in the spec first.

## 1. Critical: an installed module is not a zip

All three managers store installed modules as extracted folders in `/data/adb/modules/<id>/`
(Magisk, KernelSU, and APatch all use this layout, with `disable` / `remove` marker files).
There is no original zip on the device to copy into the library.

So "save the zip files of the modules currently installed" really means **reconstructing an
installable zip from the installed folder**. The plan never defines this (T021 says "when
zip/prop available", T022 just saves zip files). Decisions needed:

- Packager step: pull `/data/adb/modules/<id>/` over ADB (root), re-zip with `module.prop`
  at the zip root.
- Exclude state markers from the zip: `disable`, `remove`, `update` (state goes in the
  manifest instead, see gap 2).
- Preserve executable bits and symlinks; character-device dummy files (the `mknod c 0 0`
  trick used to delete system files) cannot be represented in a zip — flag modules that
  contain them and warn that a reconstructed zip may not reproduce that part unless
  `customize.sh` recreates it. Verify on device whether `customize.sh` survives install.
- The installed folder may contain runtime state/config the module wrote after install.
  Capturing it is good for migration, but the manifest should mark each zip's origin:
  `reconstructed` vs `original` (user-supplied), plus a SHA-256 hash.
- Spike before M2: reconstruct one real module from the Pixel, reinstall it from the
  reconstructed zip, confirm it works. This is the riskiest assumption in the MVP.

## 2. Module state is not in the spec

Cards and the manifest currently carry name/version/description/size/source, but not state:

- `enabled` / `disabled` (marker file) — restore must re-apply disabled state, otherwise
  staged restore silently re-enables a module the user had turned off (possibly the bad one).
- `pendingRemove` / `pendingUpdate` (`remove` marker, `/data/adb/modules_update/`) — warn
  or skip when saving a library; a pending-remove module is about to disappear.
- Add `author` and `versionCode` from `module.prop` to the card/manifest (version string
  alone cannot order or dedupe).

## 3. Remove-all and staged restore need reboot semantics

Uninstall in all three managers marks the module for removal on next boot
(`remove` marker; `ksud module uninstall <id>` does the same), and installs stage into
`modules_update` until reboot. The wizard spec only mentions reboot checkpoints *between
restore batches*. It also needs:

- A reboot checkpoint **after remove-all**, before restoring — reinstalling the same id
  while its removal is still pending can end with the restored copy being deleted at boot.
- Each restore batch: install batch → reboot → verify device back and modules present →
  next batch. (Batch size "all" = one install pass + one reboot.)
- Verification step after each reboot: re-list modules and compare against the expected set
  for that stage; stop the wizard on mismatch instead of continuing blind.

## Smaller notes

- Multi-manager default "prefer Magisk" is risky: all three share `/data/adb/modules`, so
  detection must key off the daemon (`magisk` / `ksud` / `apd`), not the folder. If more
  than one daemon is present, stop and ask — do not guess which one owns the modules.
- `updateJson` is a URL to a JSON file, not the source itself. MVP: store the URL and show
  its host as the card source; do not fetch it (offline library stays offline).
- Manifest should carry a schema version from day one (`"schemaVersion": 1`).

## Proposed amendments (exact edits)

- `spec.md`: add functional requirements for zip reconstruction (origin + hash in manifest),
  state capture/restore, and reboot-after-remove-all; add the three state fields to cards.
- `plan.md`: add a `ModulePackager` component in Core; change multi-manager default to
  "ambiguous = stop and ask".
- `tasks.md`: add a spike task before M2 (reconstruct + reinstall one module on device),
  a state-capture task in M1/M2, and reboot/verify tasks in M3/M4.
- Issue #1: short English comment noting the plan was amended with these points.

## Ready-to-paste prompt (for Cursor, meta branch only)

```text
On the meta branch of RootModuleVault, amend the planning docs only (no application code):
1. .meta/specs/001-mvp/spec.md — add requirements: (a) library zips for installed modules
   are reconstructed from /data/adb/modules/<id>/ (module.prop at zip root; exclude
   disable/remove/update markers; preserve exec bits and symlinks; warn on character-device
   files; manifest records origin reconstructed|original and SHA-256); (b) capture and
   restore module state (enabled/disabled, pendingRemove, pendingUpdate) plus author and
   versionCode; (c) staged restore includes a reboot checkpoint after remove-all and a
   verify-by-relist step after every reboot.
2. .meta/specs/001-mvp/plan.md — add ModulePackager to Core; multi-manager detection keys
   off the daemon binary (magisk/ksud/apd) and stops to ask when ambiguous instead of
   preferring Magisk; manifest carries schemaVersion.
3. .meta/specs/001-mvp/tasks.md — add a pre-M2 spike: reconstruct one installed module's
   zip and reinstall it on a real device; add state capture to M1/M2 and reboot/verify
   tasks to M3/M4.
Keep .meta/plans/mvp.md and the constitution consistent with the above.
```
