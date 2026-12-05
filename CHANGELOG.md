# Changelog

## v1.6.0

- Fix instance sign-in isolation by giving every instance its own VS Code shared-storage database through `--shared-data-dir` and `VSCODE_PORTABLE`, instead of falling back to `%USERPROFILE%\.vscode-shared`.
- Isolate the main profile with its own root-level `shared-data` folder so the installed VS Code and launcher instances no longer share authentication tokens.
- Regenerate launcher and `launch.bat` arguments automatically for existing instances while leaving `data/user-data` and installed VS Code data untouched.
- Add three instance types: shared core with shared extensions, shared core with empty extensions, and fully separate with a copied core, root extensions, and main settings.
- Preserve existing profiles, extensions, and VS Code core during updates. Authentication is intentionally not copied; sign in once per instance after upgrading.

## v1.5.0

- Copy `Code.exe` into each instance so VS Code portable mode uses the adjacent per-instance `data/user-data` profile instead of resolving the shared core path; preserve each instance's GitHub sign-in across launches.
- Migrate existing instances to the corrected portable layout without overwriting profile data.
- Add Shared Core and Separate VS Code modes, with safe core refresh and version-specific folder handling.

## v1.3.0

- Launch each instance directly with absolute, instance-specific user-data and extension paths so VS Code authentication and editor state remain scoped to that instance across launches.
- Clone only user preferences (settings, keybindings, tasks, and snippets); do not copy VS Code authentication/session storage into a new instance.
- Preserve existing instance profiles and sign-in state during updates.

## v1.2.0

- Improve instance session isolation and login retention by detecting/removing legacy portable `vscode/data` before launch, normalizing instance launch scripts, and ensuring each launch uses the correct per-instance `--user-data-dir` and extension directory.
- Make the installer update-safe: detect existing VS Launcher/VS Code installations, allow browsing for the install directory, patch/update in place, and preserve existing VS Code core, instances, profiles, extensions, and login sessions.
- Rebuild and include the v1.2 launcher, setup installer, and portable archive.

## v1.1.1

- Fix migration failures on deeply nested VS Code extension paths by using Robocopy's long-path-capable tree copy, preserving existing destination files, and retrying incomplete migrations safely.

## v1.1.0

- Isolate each VS Code instance's settings, sign-ins, and extension session data by preventing the shared portable `data/` folder from overriding per-instance paths.
- Migrate existing main profile and shared extensions without overwriting existing files; preserve the old portable data in a backup folder.
- Rebuild and include the v1.1 launcher, setup installer, and portable archive.
