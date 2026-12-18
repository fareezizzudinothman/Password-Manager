# Password Manager

An offline password manager for Windows. Your passwords are kept in one encrypted file on your own PC, with no account and no cloud service.

![Dashboard with folders on the left and passwords on the right](docs/screenshots/dashboard.png)

## Features

- **Encrypted vault:** AES-256-GCM, with the key protected by Argon2id
- **Master password**, plus an optional code from Microsoft Authenticator
- **One-time recovery key** in case you forget the master password
- **Tags** on each password, and a filter to show only one tag
- **Folders** for your passwords: Server, Website, Network and Homelab to start with, and you can add your own
- **Password generator:** 12, 14, 18 or 20 characters, with rules you can change
- **Expired and expiring passwords** shown with one click
- **Expiry alerts:** a message 7 days before a password expires, by Telegram, Gmail or WhatsApp
- **CSV import and export**, including files from KeePass and KeePassXC
- **8 themes**, light and dark
- **Auto-lock**, and copied passwords are cleared from the clipboard

## Screenshots

All entries shown are made up.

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

## Keep these safe

- **Master password:** nobody can reset it for you. Five random words work well. Common or simple passwords are refused.
- **Recovery key:** it is shown only once. Keep it on paper, away from the vault file. Changing the master password gives you a new one.
- **Vault file (`.pmvault`):** copy it somewhere safe regularly. If it is lost and you have no copy, the passwords cannot be recovered.
- **Exported CSV files** show every password in plain text. Delete them after use.

## Good to know

- The authenticator code is checked by the app after the vault is decrypted. It does not protect a stolen vault file from someone who also has the master password, so choose a strong one.
- Alerts contain only the entry's name and expiry date, never the password. The service you choose can read them.
- WhatsApp alerts use CallMeBot, a free unofficial service.
- The app has not had an independent security review.

## Build from source

You need the .NET SDK, version 6 or later. Run this from the main folder:

```powershell
dotnet publish src/PasswordManager.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist
```

---

Originally created by FareezIO. © 2026 FareezIO. Released under the [MIT License](LICENSE).
