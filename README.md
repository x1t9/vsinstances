# VS Launcher v1.5.0 (Portable Multi-Instance Visual Studio Code)

VS Launcher manages portable VS Code instances. Each instance has its own `Code.exe` beside a private `data/` folder. This placement matters: VS Code portable mode uses the `data/` folder beside the executable and can ignore `--user-data-dir`. The launcher therefore copies `Code.exe` into each instance so that its GitHub sign-in, settings, and extension state persist in that instance across launches and updates.

## Install and update

- **Installer:** Run `VSLauncherSetup.exe`. It detects an existing installation when possible; choose or browse to the correct folder, then install or update. Existing instance profiles, extensions, and the VS Code core are preserved.
- **Portable:** Extract `installer/VSLauncher-Portable.zip` to a writable folder and run `Launcher.exe`. To update, replace the launcher and installer files without removing instance folders.
- If the portable VS Code core is not installed, click **Install VS Code**. The official Windows x64 archive is downloaded into `vscode/`.

The launcher and installer request administrator privileges. Approve the Windows UAC prompt and use a writable installation folder.

## Use instances

Create an instance and choose one of the core modes:

- **Shared Core** links VS Code core files and folders from `vscode/` into the instance, while copying `Code.exe`.
- **Create Separate VS Code** copies the VS Code core into the instance.

Both modes keep the instance's profile and extensions in `data/user-data/` and `data/extensions/`. Existing instances are migrated to this layout without replacing profile files. Sign in once in each instance; sessions are not copied from the main VS Code profile or another instance. Profile cloning copies settings, keybindings, tasks, and snippets only.

Select an instance to launch it, open its folder, create a desktop shortcut, rename it, refresh the instance list, or delete it and its data. Shortcuts launch the instance directly. Shared Core links additional version-specific core folders during refresh; Separate VS Code copies new folders and refreshes its core after VS Code updates.

## Files and data

- `Launcher.exe` is the VS Launcher application.
- `vscode/` contains the downloaded VS Code core; it is not included in the repository or portable package.
- Root `user-data/` and `extensions/` are used by **Open Main**. Each instance's `data/user-data/` is its persistent, separate VS Code profile, including its authentication/session state.
- Instance folders contain `Code.exe`, `launch.bat`, `instance.json`, and private `data/user-data/` and `data/extensions/` folders.
- `_template/launch.bat` is the sample instance launch script.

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
