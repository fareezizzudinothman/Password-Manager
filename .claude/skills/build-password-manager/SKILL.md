---
name: build-password-manager
description: Build PasswordManager.exe and put the new version into dist without touching the owner's vault or open app. Use when asked to build, rebuild, publish, release or update the exe, or after finishing a code change.
---

# Build Password Manager

The owner runs `dist\PasswordManager.exe`, and their real vault may be in `dist\` too.

1. Publish to a temporary folder, never straight to `dist`:

   ```powershell
   dotnet publish src/PasswordManager.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o <temp>\pub
   ```

2. Only if the owner asked for tests, test that exe with the `test-password-manager` skill.
3. Check whether the owner has the app open: `Get-Process PasswordManager -ErrorAction SilentlyContinue | Select-Object Id, Path`. If the one in `dist` is running, ask them to close it. Never close it for them: unsaved input would be lost.
4. Hash `dist\*.pmvault*`, copy only `PasswordManager.exe` into `dist`, then hash again. The vault hashes must be the same, and the copied exe must match the one just built.
5. Tell the owner to open the app again from File Explorer.

Never clean or delete `dist`, and never open a `*.pmvault` file that is not a test vault.

The version, company and copyright shown in the file's Properties are in `src/PasswordManager.App/PasswordManager.App.csproj`.
