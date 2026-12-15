# RootModuleVault

Desktop admin for Android root modules over ADB.

Attach your phone, save a library of your installed modules (list + zip files + parsed metadata), and reinstall them easily on another device. Remove all modules and restore them staged — one by one, three by three, or all at once — to find the one causing trouble.

- Root managers: Magisk, KernelSU, APatch (detected by daemon)
- Library zips: prefer original via `updateJson` when version matches; else reconstruct from `/data/adb/modules/<id>/`
- Technology: .NET 10 + Avalonia (desktop first; mobile later from the same core)

## Build

```bash
dotnet build RootModuleVault.sln
dotnet run --project src/RootModuleVault.Desktop
```

Requires `adb` on `PATH` (or bundled under `platform-tools/` next to the app).

## User data (`%AppData%`)

Libraries, LSPosed extras, and related config live under a dedicated folder:

```text
%AppData%\RootModuleVault\
  libraries\          Saved module libraries (zips + manifest + extras)
  logs\               Reserved for session logs
```

On Windows that is typically `C:\Users\<you>\AppData\Roaming\RootModuleVault\`.  
If you previously saved libraries under Documents, they are copied into AppData on first launch.

## Changelog

See [CHANGELOG.md](CHANGELOG.md) for every notable change (Keep a Changelog).

## Planning

Product specs live on the `meta` branch under `.meta/`. Tracking: [issue #1](https://github.com/Jon2G/RootModuleVault/issues/1).

## Layout

```text
src/RootModuleVault.Core      Shared ADB, adapters, packager, library, restore
src/RootModuleVault.Desktop   Avalonia UI
tests/RootModuleVault.Core.Tests
```
