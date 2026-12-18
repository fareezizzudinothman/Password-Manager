---
name: add-alert-service
description: Add or change a service that sends the password expiry alerts (now Telegram, Gmail and WhatsApp), or change the alert message. Use when asked to send alerts by another app, or when a service changes how it works.
---

# Add an alert service

Read "Expiry alerts" in `CLAUDE.md` first.

1. Check the service's current official documentation: is it free, what does the owner have to set up, and how does it report a wrong key? Some answer "OK" to a wrong key, as CallMeBot does with HTTP 203.
2. Add the channel and its sending code in `src/PasswordManager.Core/AlertSender.cs`. Failures must be `VaultException`s with a message the owner can act on.
3. Make it obey `PASSWORDMANAGER_ALERT_TEST_SERVER`, like the others, so tests never contact the real service.
4. Add its setup steps and box labels in `src/PasswordManager.App/Dialogs/SettingsDialog.xaml.cs`.
5. Add tests to `tests/PasswordManager.Tests/AlertTests.cs`: a successful send, a wrong key, no internet, and one service failing while another works.

Rules:

- Send only the entry's name, expiry date and tags. Never put a password or any other field in `alerts.dat` or a message.
- Render the message with `AlertMessage`, adding a method for the new service if its formatting differs.
- The sending key must not appear in error messages or in text that screen readers can read.
- Never send a real message, or use the owner's address or keys, in a test. The owner does the first real test with "Send test".
