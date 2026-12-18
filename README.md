# Password Manager

An offline password manager for Windows. Your passwords are kept in one encrypted file on your own PC, with no account and no cloud service.

![Dashboard with folders on the left and passwords on the right](docs/screenshots/dashboard.png)

## Features

- **Encrypted vault:** AES-256-GCM, with the key protected by Argon2id
- **Master password**, plus an optional code from Microsoft Authenticator
- **One-time recovery key** in case you forget the master password
- **Tags** on each password, a filter to show only one tag, and search that finds tags
- **Folders** for your passwords: Server, Website, Network and Homelab to start with, and you can add your own
- **Password generator:** 12, 14, 18 or 20 characters, with rules you can change
- **Expired and expiring passwords:** click Expired or Expiring within 30 days at the top to see exactly which ones
- **Quick expiry dates:** set 1, 2, 3 or 6 months or 1 year from today with one choice
- **Expiry alerts** by Telegram, Gmail or WhatsApp: a daily table of expired passwords and those expiring within a week or a month, repeated until you set a new date
- **CSV import and export**, including files from KeePass and KeePassXC
- **8 themes**, light and dark
- **Auto-lock**, and copied passwords are cleared from the clipboard

## Screenshots

All entries shown are made up. The pictures are from version 1.0.1, before tags and the expiry drop-down were added.

| Password form | Themes |
|---|---|
| ![Form for a password with name, folder, username, hostname, URL, expiry date and remarks](docs/screenshots/entry.png) | ![Eight themes to choose from in Settings](docs/screenshots/themes.png) |

The dashboard in the Midnight theme:

![Dashboard in the dark Midnight theme](docs/screenshots/dashboard-midnight.png)

## Requirements

- Windows 10 or 11, 64-bit
- [Microsoft .NET Desktop Runtime](https://dotnet.microsoft.com/download/dotnet) 6 or later, x64

Internet is needed only for expiry alerts.

## Install

1. Install the .NET Desktop Runtime.
2. Download `PasswordManager.exe` from the [Releases](https://github.com/fareezizzudinothman/Password-Manager/releases) page.
3. Open it and choose **Create a new vault**.

Windows may warn about an unknown publisher because the app is not signed.

## Update to a new version

1. Close the app and copy your `.pmvault` file somewhere safe.
2. Download the new `PasswordManager.exe` and put it in place of the old one.
3. Open it and unlock your vault as usual. Your passwords stay in the vault file, not in the exe.

After using tags, do not go back to a version before 1.0.3: it would remove the tags when it saves.

## Versions

- **1.0.4:** clearer expiry alerts: a table grouped into expired, within 1 week and within 1 month, sent daily until a new expiry date is set; tags included; subject starts with SERVER PASSWORD CHANGE; a new app icon
- **1.0.3:** tags and a tag filter; click the expiry counts to see those passwords; quick expiry dates
- **1.0.2:** security update. Changing the master password replaces the vault's inner key and gives a new recovery key; weak master passwords are refused
- **1.0.1:** Help page, MIT License
- **1.0.0:** first release

## Keep these safe

- **Master password:** nobody can reset it for you. Five random words work well. Common or simple passwords are refused.
- **Recovery key:** it is shown only once. Keep it on paper, away from the vault file. Changing the master password gives you a new one.
- **Vault file (`.pmvault`):** copy it somewhere safe regularly. If it is lost and you have no copy, the passwords cannot be recovered.
- **Exported CSV files** show every password in plain text. Delete them after use.

## Good to know

- The authenticator code is checked by the app after the vault is decrypted. It does not protect a stolen vault file from someone who also has the master password, so choose a strong one.
- Alerts contain only the entry's name, expiry date and tags, never the password. The service you choose can read them.
- WhatsApp alerts use CallMeBot, a free unofficial service.
- The app has not had an independent security review.

## Build from source

You need the .NET SDK, version 6 or later. Run this from the main folder:

```powershell
dotnet publish src/PasswordManager.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist
```

The tests run with `dotnet test tests/PasswordManager.Tests`. They use temporary vaults only.

---

Originally created by FareezIO. © 2026 FareezIO. Released under the [MIT License](LICENSE).
