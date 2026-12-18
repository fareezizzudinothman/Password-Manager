# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

A KeePass-style offline password manager for Windows, delivered as a single `PasswordManager.exe` (C#, WPF, .NET). The owner's requirements:

1. Log in with a master password, plus an optional Microsoft Authenticator (TOTP) code.
2. Dashboard with custom folders on the left (defaults: Server, Website, Network, Homelab) and that folder's passwords on the right.
3. Per entry, name and password are mandatory; URL, hostname, expiry date and remarks are optional. (An optional username and optional tags were added to the original list.)
4. Password length 12, 14, 18 or 20 (default 20), with capital, small, number and symbol all required by default and adjustable in Settings.
5. Passwords are generated or typed by the user.
6. CSV export and import.
7. Strong encryption at rest.
8. A message 7 days before a password expires, with the entry's name and expiry date, checked daily.

Added later at the owner's request: tags with a dashboard filter, clickable expiry counts, and a drop-down that sets the expiry date 1, 2, 3 or 6 months or 1 year from today. Since 1.0.4 the alert (requirement 8) is a daily table, chosen by the owner by poll: sections Expired, Within 1 week and Within 1 month; name, expiry date, days and tags; subject "SERVER PASSWORD CHANGE: " plus counts, in capitals; emoji section icons; a closing reminder line. It repeats daily while anything is expired or due within 7 days, until the expiry date moves.

Decisions the owner made:

- The master password is always required; 2FA is an optional second step, never an alternative.
- The vault location is chosen at first run.
- AES-256-GCM with Argon2id.
- A one-time recovery key.
- Alerts go out by Telegram, Gmail or WhatsApp, any combination, chosen in Settings. WhatsApp uses CallMeBot (free, unofficial), whose bot was full for new sign-ups in December 2026, which is why the other two exist.

## Where everything is saved

| What | Location | Contents and protection |
|---|---|---|
| Vault | Chosen by the user, `*.pmvault` (Documents is suggested) | All entries, folders, settings and the 2FA secret. AES-256-GCM; opens with the master password or recovery key |
| Vault backup | `*.pmvault.bak` beside the vault | Only the previous save, so not a substitute for a separate copy |
| Last vault used | `%APPDATA%\PasswordManager\last-vault.json` | The vault's path only, not encrypted. Cleared when the file is missing |
| Chosen theme | `%APPDATA%\PasswordManager\theme.json` | The theme's name only, not encrypted |
| Alert reminders | `%APPDATA%\PasswordManager\alerts.dat`, only while alerts are on | Entry names, expiry dates, tags, check time, day last sent, last result, recipient and sending key (bot token, app password or CallMeBot key). DPAPI: readable only by this Windows account on this PC |
| Daily check | Task Scheduler Library, "Password Manager expiry alerts", only while alerts are on | Full path of the exe, the config folder and the time |
| CSV export | Chosen by the user | Every password in plain text; delete after use |

- The recovery key is never saved anywhere; it is shown once.
- Never open, change or delete the owner's `*.pmvault` files, and never clean or delete `dist\` while one may be in it.
- After moving the exe, open it once and unlock the vault, so the scheduled task gets the new path.
- On a new PC, copy the vault and the exe. Alerts must be set up again there.
- The exe must be started from File Explorer, not from inside the Claude app, which may give it a private copy of `%APPDATA%` that the scheduled task cannot see.

## Commands

Run from the repository root.

```powershell
# Build the exe into dist\ (the app must be closed; otherwise publish to another folder first)
dotnet publish src/PasswordManager.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist

# Core tests; then a single test
dotnet test tests/PasswordManager.Tests
dotnet test tests/PasswordManager.Tests --filter "FullyQualifiedName~Recovery_key_opens"
```

The projects target `net6.0` so that they build with the .NET 6 SDK or later. `RollForward=LatestMajor` makes the app run on the newest installed runtime. The exe is framework-dependent, so another PC needs a .NET Desktop Runtime (6 or later).

Not tested as of December 2026: scanning the 2FA code with a real phone, and alert delivery through the real Telegram, Gmail and CallMeBot services (tests use local stand-ins; only their refusal of made-up logins was checked). The screens added in 1.0.2 and 1.0.3 (new recovery key after a password change, tag box and filter, clickable counts, expiry drop-down) were built and covered by core tests, but not viewed or clicked in the running app. The 1.0.4 alert table was checked only in tests, not as it looks in real Telegram, Gmail or WhatsApp. Its new icon was checked in the window title and File Explorer.

## Releases

- GitHub: https://github.com/fareezizzudinothman/Password-Manager (public). Commit with the owner's GitHub noreply address.
- The version is `<Version>` in `src/PasswordManager.App/PasswordManager.App.csproj`. Raise it for every exe the owner will publish.
- The owner publishes each release on GitHub by hand, uploading only `dist\PasswordManager.exe`. Afterwards, check through the public API that it is the latest release, not a draft, has that one file, and that its SHA-256 equals `dist\PasswordManager.exe`.
- Tags are `v1.0.0`, `v1.0.1`, `1.0.2` (no "v", by mistake; leave it) and `v1.0.3`. Use the "v" form from now on.
- The README's "Versions" list and screenshots describe each release; update them with it. The screenshots date from 1.0.1. Make new ones only from a throwaway vault with made-up entries, drawn from the app's own windows, never captured from the screen.
- A vault saved by a newer version can lose data in an older one (1.0.2 drops tags), so tell users not to go back.

## Skills

Step-by-step procedures in `.claude/skills/`: `build-password-manager`, `test-password-manager`, `add-app-theme`, `add-alert-service`, `fix-missing-expiry-alerts`, `change-vault-data`.

## Architecture

- `src/PasswordManager.Core`: no UI. Encryption, vault file, password rules, TOTP, CSV, theme colours.
- `src/PasswordManager.App`: WPF with code-behind, no MVVM framework. `MainWindow` owns the unlocked session and auto-lock, and swaps between `LoginView` and `DashboardView`.

### Vault file (`VaultSession`, `VaultCrypto`)

A `.pmvault` file is JSON with a plain header and an encrypted payload. A random 256-bit vault key encrypts the whole payload: entries, folder names, settings and the TOTP secret. The header stores that vault key twice, in "slots" wrapped by Argon2id-derived keys: one from the master password, one from the recovery key.

- The serialized header is the payload's AES-GCM associated data. Adding, renaming or reordering properties on `Header`, `KeySlot`, `KdfParams` or `SealedBox` therefore makes existing vaults unreadable; bump `Version` and handle the old layout. Properties can be added to `VaultData` safely.
- All changes go through `VaultSession.Commit`, which edits a copy, writes a temp file, swaps it in (keeping `.bak`), and only then updates `Data`. Never mutate `Data` directly.
- `Commit` throws `VaultConflictException` if the file changed on disk since it was read (for example through OneDrive). In the UI, use `Ui.Commit`, which handles this and other save errors.
- Changing the master password, making a new recovery key and recovering all go through `Rekey`: new vault key, new recovery key, and `.bak` deleted (`LeftoverBackup` is set if that fails, and the UI warns). Never re-wrap the old vault key, as versions before 1.0.2 did: an old copy plus the old password would then open every later version. Recovery also turns 2FA off.
- `MasterPasswordRules` refuses weak new master passwords. Never apply it when opening a vault.
- 2FA is a check made by the app after decryption. It adds no cryptographic strength against someone who has the file and the master password.

### Expiry alerts (`ExpiryAlerts`, `AlertSender` in Core; `Alerts`, `DailyTask` in App)

- Flow: Windows starts the exe at the set time; it reads `alerts.dat`, sends each service one message if anything is expired or due within 7 days and that service has not had one today, records the result and exits. Windows itself knows only the time, not the expiry dates.
- The app does not need to be open, but the user must be signed in to Windows (a locked screen is fine) and online. A missed run starts when the PC is next available (`StartWhenAvailable`; this catch-up has not been tested).
- A Windows scheduled task runs `PasswordManager.exe --check-expiry "<config folder>"` daily at a time chosen in Settings (default 09:00), or later if the PC was off. One task serves all vaults on the PC, so `Alerts.SetCheckTime` writes the time to every feed; `EnsureTask` restores it if the task was edited. It runs without a window and while the vault is locked.
- It therefore reads `alerts.dat` in the config folder, encrypted with DPAPI for the Windows account: entry names, expiry dates, tags, the day each service was last sent the message, and the sending key. Never put passwords or any other entry field in it; the owner chose to add tags and nothing else.
- `VaultData.AlertId` links a vault to its feed in that file. Alerts are per PC; the sending details are not in the vault.
- `Ui.Commit` and unlocking both refresh the feed. Unlocking also repairs the task if the exe moved. A failed send stays due and is retried the next day; the dashboard shows the error.
- A feed can have one target per channel. `AlertFeed.SentOn` and `AlertFeed.Errors` are kept per channel, so a failing service does not repeat or block the others. `AlertFeed.Target` only reads files from the first version; `SentBy` in files before 1.0.4 is ignored.
- The daily check cannot see passwords, so it learns that one was changed only when its expiry date moves. Expired entries are always included.
- `AlertMessage` writes one alert per service: an HTML table plus plain text for Gmail, `<pre>` columns for Telegram (parse_mode HTML), and ``` columns for WhatsApp. Each section shows at most 20 rows, which keeps Telegram under its 4096-character limit.
- `PASSWORDMANAGER_ALERT_TEST_SERVER` redirects every channel to a loopback address for tests. With `PASSWORDMANAGER_CONFIG_DIR` set, the task gets a separate "(test)" name.
- CallMeBot answers HTTP 203 for a wrong key. Gmail often hangs up after a refused sign-in instead of returning an error. Gmail needs an app password, which Google hides when 2-Step Verification is off and may block on work or school accounts.

### UI rules

- Argon2 operations go through `Ui.Guard` with `Task.Run`. `Guard` raises `Ui.Busy`, which holds off auto-lock.
- Auto-lock closes every open dialog and disposes the session. It also covers the 2FA code page, where the vault is already decrypted. `RecoveryKeyDialog` blocks locking, because its key cannot be shown again.
- Expected failures are `VaultException`s, whose messages are written for the user.
- Copy secrets only through `SecretClipboard`; it keeps them out of clipboard history and clears them later.
- Colours come from the chosen `Theme` (Core); `Themes` (App) turns each into a brush of the same name. Use them only through `DynamicResource`. `Controls.xaml` redraws the standard controls, whose Windows versions do not suit dark themes. The theme is per PC, not in the vault, because the login page needs it.
- `HelpDialog` (Help on the login page and dashboard) tells users what the app needs and what to keep safe. Update it when those facts change.
- The copyright line comes from the `Footer` style in `App.xaml`: `MainWindow` shows it, and the `Dialog` style adds it (and scrolling) to every dialog that uses it. Settings leaves the line out at the owner's request (`NoFooter` template). The exe details are in the App `.csproj`.

### Behaviour worth knowing

- Typed passwords must meet the character rules and be at least 12 characters long. A setting turns this off. Unchanged and imported passwords are exempt.
- The three counts at the top of the dashboard are buttons (`ExpiryFilter`) that filter the list, together with the folder, tag and search. The counts always cover the whole folder.
- The expiry drop-down in `EntryDialog` only fills in the date from today; nothing renews an expiry date by itself when a password changes.
- Tags (`Entry.Tags`, helpers in `Tags`) are free text, compared ignoring case. The dashboard filter lists only the tags used in the open folder. In CSV they are one "Tags" column, comma-separated.
- CSV files hold plain-text passwords, so export asks for the master password. Import also accepts KeePass and KeePassXC column names, and skips exact duplicates.
- `PASSWORDMANAGER_CONFIG_DIR` replaces `%APPDATA%\PasswordManager` for tests.

---

Originally created by FareezIO. © 2026 FareezIO. Released under the MIT License.
