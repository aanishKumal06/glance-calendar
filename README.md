# Deadlines for Windows

A small tray app that shows what's in your Google Calendar: every event for **today and tomorrow**, plus your **Google Tasks**. It's the Windows version of the Deadlines macOS menu bar app.

Click the calendar icon in the tray to see the list, grouped into Overdue / Today / Tomorrow / Next 7 days / Later. Events disappear once they end, and events in progress show "now · ends in 20m". A red badge on the icon counts overdue tasks, and hovering over it shows what's on now and next.

## Install

1. Download **`Deadlines.exe`** from the [latest release](../../releases/latest). Nothing else to install.
2. Double-click it. If Windows shows "Windows protected your PC", click **More info → Run anyway**. The app isn't code-signed yet.
3. Click **Connect Google Calendar**, pick your account in the browser and click **Allow**.

That's it. To keep it running, open **Settings** and turn on **Launch at login**.

> Until the app is verified by Google, the sign-in page may show "Google hasn't verified this app". Click **Advanced → Go to Deadlines**. The app only asks for read-only access to your calendars and tasks.

## Features

- Shows all your calendars (your own, shared, Holidays, Birthdays…). Untick any in Settings.
- Google Tasks with a due date show with a checkbox icon. Choose how far ahead to show them (7–180 days) and whether to keep showing overdue tasks.
- Declined invitations and "working location" markers are left out, as in Google Calendar.
- Click a row to open it in Google Calendar or Tasks. Hover and click ✓ to hide it from the list. This doesn't change anything in Google.
- Follows Windows light/dark mode, refreshes every 2 minutes, and countdowns update every minute.
- Your sign-in is stored encrypted for your Windows account only (`%AppData%\Deadlines`). Settings → **Disconnect** removes it and revokes access.

---

## Developer setup

Needs the [.NET 9 SDK](https://dotnet.microsoft.com/download) (`winget install Microsoft.DotNet.SDK.9`).

```powershell
dotnet test                       # logic tests
dotnet run --project src/Deadlines
```

Try the UI without Google: `$env:DEADLINES_DEMO = "1"; dotnet run --project src/Deadlines`

### Google sign-in (one time, free)

1. Open [Google Cloud Console](https://console.cloud.google.com/), create a project (e.g. "Deadlines"), and enable the **Google Calendar API** and the **Google Tasks API**.
2. **OAuth consent screen**: User type **External**. Fill in the app name and support email, and add the scopes `.../auth/calendar.readonly` and `.../auth/tasks.readonly`. While it's in *Testing*, add your own Google account under **Test users**.
3. **Credentials → Create credentials → OAuth client ID → Desktop app**.
4. On that client click **Download JSON**, rename the file to `client_secrets.json` and put it in the repo root (next to `DeadlinesForWindows.sln`). It's git-ignored, and every build embeds it into `Deadlines.exe`. Alternatively, put it next to `Deadlines.exe`.
5. For GitHub releases: repo **Settings → Secrets and variables → Actions → New repository secret**, name `GOOGLE_CLIENT_SECRETS`, value = the whole contents of `client_secrets.json`. The release workflow writes the file before building.
6. To let anyone sign in without the warning, publish the app and submit it for verification. It needs a privacy policy page and a short demo video.

### Release

Push a version tag and GitHub Actions builds `Deadlines.exe` and attaches it to a release:

```powershell
git tag v1.0.0
git push origin v1.0.0
```

To build the same file locally:

```powershell
dotnet publish src/Deadlines -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```
