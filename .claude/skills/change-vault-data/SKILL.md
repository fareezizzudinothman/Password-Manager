---
name: change-vault-data
description: Safely add or change what the Password Manager vault stores, such as a new field on an entry or a new setting, without making existing vaults unreadable. Use before editing VaultData, VaultSession, VaultCrypto or the CSV format.
---

# Change vault data

A mistake here can lock the owner out of every password. Read "Vault file" in `CLAUDE.md` first.

**Safe:** adding a property with a default value to `VaultData`, its entries or its settings. Old vaults open and get the default.

**Not safe:** adding, renaming or reordering anything on `Header`, `KeySlot`, `KdfParams` or `SealedBox`, or renaming or removing a stored property. The first makes existing vaults unreadable; the second silently loses data. If it is really needed, raise `Version`, keep code that reads the old layout, and test that a vault made by the current version still opens.

For a new entry field:

1. Add it to the entry class with a default.
2. Add it to `EntryDialog`, and to the dashboard table if it should show there. Update search if it should be searchable.
3. Add it to CSV export and import; a file without the column must still import.
4. Keep it out of `alerts.dat`.
5. Test saving and reopening, a CSV round trip, and opening a vault that lacks the field.

For a new setting, note that `SettingsDialog.OnSave` builds a new `VaultSettings`, so a setting left out there is reset on every save.

Change stored data only through `VaultSession.Commit` (`Ui.Commit` in the app). Test only with test vaults, never with a copy of the owner's.

A preference needed before unlocking, such as the theme, belongs in `AppConfig`, and must not be secret because it is not encrypted.
