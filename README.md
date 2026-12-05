# VS Launcher v1.6.0 (Portable Multi-Instance Visual Studio Code)

VS Launcher manages portable VS Code instances. Each instance has its own `Code.exe`, profile, extensions, and VS Code shared storage. The launcher supplies absolute `--user-data-dir`, `--extensions-dir`, and `--shared-data-dir` paths and sets `VSCODE_PORTABLE` for the instance process. That keeps sign-in/session secrets, settings, and extensions inside the instance instead of in the machine-wide `%USERPROFILE%\.vscode-shared` database.

## Install and update

- **Installer:** Run `VSLauncherSetup.exe`. It detects an existing installation when possible; choose or browse to the correct folder, then install or update. Existing instance profiles, extensions, and the VS Code core are preserved.
- **Portable:** Extract `installer/VSLauncher-Portable.zip` to a writable folder and run `Launcher.exe`. To update, replace the launcher and installer files without removing instance folders.
- If the portable VS Code core is not installed, click **Install VS Code**. The official Windows x64 archive is downloaded into `vscode/`.

The launcher and installer request administrator privileges. Approve the Windows UAC prompt and use a writable installation folder.

## Use instances

Create an instance and choose one of three types:

- **Shared core + shared extensions** links the VS Code core from `vscode/` into the instance (while copying `Code.exe`) and uses the root `extensions/` folder.
- **Shared core + empty extensions** links the same core, but starts with a private, empty `data/extensions/` folder.
- **Fully separate (copy main)** copies the full VS Code core, copies the root `extensions/` folder, and clones the main profile's settings, keybindings, tasks, and snippets. Nothing is shared afterward.

Every type gets a private `data/user-data/` profile and `data/shared-data/` shared-storage folder. Authentication is never copied between instances or from the installed VS Code; sign in once in each instance. Existing profiles are migrated to this layout without replacing profile files.

Select an instance to launch it, open its folder, create a desktop shortcut, rename it, refresh the instance list, or delete it and its data. Shortcuts launch the instance directly. Shared-core instances link additional version-specific core folders during refresh; separate instances copy new folders and refresh their core after VS Code updates.

## Files and data

- `Launcher.exe` is the VS Launcher application.
- `vscode/` contains the downloaded VS Code core; it is not included in the repository or portable package.
- Root `user-data/` and `extensions/` are used by **Open Main**. Root `shared-data/` is the main profile's private VS Code shared storage.
- Each instance's `data/user-data/`, `data/extensions/`, and `data/shared-data/` hold its profile, extensions, and authentication/session state.
- Instance folders contain `Code.exe`, `launch.bat`, `instance.json`, and the private `data/` folders.
- `_template/launch.bat` is the sample instance launch script.

Always launch shared-core instances with the launcher or their desktop shortcut. Double-clicking `Code.exe` directly bypasses the isolation flags and `VSCODE_PORTABLE`, so it would fall back to the machine-wide shared storage. Fully separate instances are self-contained and can also be started from their own `Code.exe`.

## Build

Build the Windows launcher from source with the .NET SDK:

```powershell
dotnet build Launcher.csproj -c Release
```

The project targets .NET Framework 4.8 and restores its reference assemblies through NuGet. To build the installer after building the launcher, copy the built launcher to the repository root and build the installer project:

```powershell
Copy-Item bin\Release\net48\Launcher.exe Launcher.exe
dotnet build installer\VSLauncherSetup.csproj -c Release
```

The installer embeds the root `Launcher.exe`.

## License

VS Launcher is licensed under the [MIT License](LICENSE).
