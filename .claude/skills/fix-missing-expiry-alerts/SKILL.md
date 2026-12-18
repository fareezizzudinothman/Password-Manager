---
name: fix-missing-expiry-alerts
description: Find out why a password expiry alert did not arrive, came late, or cannot be turned on. Use when the owner says an alert is missing or asks whether the daily check is working.
---

# Fix missing expiry alerts

Start with what the app shows: the dashboard and Settings > Alerts give the last check and the last error for each service. Then look at the Windows task, which is safe to read:

```powershell
Get-ScheduledTask -TaskName 'Password Manager expiry alerts' | Get-ScheduledTaskInfo
```

```powershell
(Get-ScheduledTask -TaskName 'Password Manager expiry alerts').Actions | Format-List Execute, Arguments
```

| Finding | Meaning |
|---|---|
| No task | Alerts are off, or were turned on in an app started from inside the Claude app. Start the exe from File Explorer and turn them on again |
| `Execute` is not where the exe is now | The exe was moved. Open it and unlock the vault once; that repairs the task |
| `LastTaskResult` is 1 | The check ran but something failed to send. Read the error in Settings > Alerts |
| `LastRunTime` is old | The PC was off, or the owner was not signed in to Windows |
| Everything looks fine | Nothing may be due: a message goes out once a day while an entry is expired or expires within 7 days. Entries due later than that are only listed. A message stops when the expiry date is moved |

A failed alert stays due and is tried again at the next daily check.

Services:

- **Gmail:** needs an app password, not the normal one. If Google says app passwords are not available, 2-Step Verification is off or the account (often work or school) does not allow them. Suggest Telegram.
- **WhatsApp:** CallMeBot's bot can be full for new sign-ups.
- **Telegram:** the owner must first send their bot a message.

Do not run the owner's task to test it, since that sends real alerts; ask them to press "Send test". Do not print or decrypt `alerts.dat`.
