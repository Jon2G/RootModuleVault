# RootModuleVault

Desktop admin for Android root modules over ADB.

Attach your phone, save a library of your installed modules (list + zip files + parsed metadata), and reinstall them easily on another device. Remove all modules and restore them staged — one by one, three by three, or all at once — to find the one causing trouble.

- Root managers: Magisk, KernelSU, APatch (detected by daemon)
- Library zips: prefer original via `updateJson` when version matches; else reconstruct from `/data/adb/modules/<id>/`
- Technology: .NET 10 + Avalonia 12 (single cross-platform desktop app with shared UI-free core)

## Build & Run

Using the helper script (Linux, macOS, or Git Bash on Windows):

```bash
./scripts/build.sh                   # Build RootModuleVault.slnx + run Core tests
./scripts/build.sh --no-test         # Build only
./scripts/build.sh test              # Build + run Core tests
./scripts/build.sh run               # Build + launch Desktop app
./scripts/build.sh -c Release        # Release configuration
```

Or invoke `dotnet` directly:

```bash
dotnet build RootModuleVault.slnx
dotnet test tests/RootModuleVault.Core.Tests
dotnet run --project src/RootModuleVault.Desktop
```

Requires `adb` on `PATH` (or bundled under `platform-tools/` next to the app, or configured in Settings).

## User data

Libraries, LSPosed extras, and related config live under the OS user-config folder:

```text
<AppData>/RootModuleVault/
  libraries/          Saved module libraries (zips + manifest + extras)
  logs/               Reserved for session logs
```

- **Windows:** `%AppData%\RootModuleVault\` (typically `C:\Users\<you>\AppData\Roaming\RootModuleVault\`). If you previously saved libraries under Documents, they are copied into AppData on first launch.
- **Linux:** `${XDG_CONFIG_HOME:-~/.config}/RootModuleVault/`.

## Changelog

See [CHANGELOG.md](CHANGELOG.md) for every notable change (Keep a Changelog).

## Planning

Product specs live on the `meta` branch under `.meta/`. Tracking: [issue #1](https://github.com/Jon2G/RootModuleVault/issues/1).

## Layout

```text
RootModuleVault.slnx             Cross-platform solution (Core + Desktop + Core.Tests)
scripts/build.sh                 Build/test/run helper script
src/RootModuleVault.Core         Shared ADB, adapters, packager, library, restore
src/RootModuleVault.Desktop      Cross-platform Avalonia 12 UI
tests/RootModuleVault.Core.Tests Shared Core unit tests
```
