---
name: test-password-manager
description: Run and read the Password Manager tests, both the core tests and the full app test that drives the real exe. Use only when the owner asks for tests, or when a test they asked for fails.
---

# Test Password Manager

1. Core tests (encryption, vault, password rules, CSV, alerts, themes), about 10 seconds:

   ```powershell
   dotnet test tests/PasswordManager.Tests
   ```

2. Full app test, about 5 minutes. The script, `tests\ui-smoke.ps1`, is not in the repository; skip this step when it is missing. Use a new folder each time; with an old one the app opens the old test vault:

   ```powershell
   powershell -STA -ExecutionPolicy Bypass -File tests\ui-smoke.ps1 -Exe <temp>\pub\PasswordManager.exe -WorkDir <new empty folder>
   ```

   Ask the owner not to use the mouse or keyboard meanwhile. The test uses its own vault, settings folder, scheduled task and stand-in message server, so it never touches the real ones.

3. Look at the screenshots in the work folder. A pass does not show that a page looks right. From the theme step onwards they are in the dark Midnight theme.

## When the app test fails

- Open `failure.png` in the work folder first.
- Run it once more. An extra character in a box, or a check that fails in a part nobody changed, usually means a key was pressed during the test. If it fails twice in the same place, it is a real fault.
- "control ... not found" after a UI change: the script finds controls by `x:Name`.
- To capture a drop-down list, find the window with class `Popup` and use `[Helper]::Shot` on it. Do not copy from the screen, which may show the owner's other windows.

## What the tests cannot show

Scanning the 2FA code with a real phone, delivery by the real Telegram, Gmail and WhatsApp services, and a missed daily check after the PC was off. Say so rather than reporting them as tested.
