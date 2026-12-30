# TikTok on death

Opens TikTok on top of League of Legends when you die, and puts you back in the game, with TikTok muted, when you respawn.

**[Download tiktok.exe](https://github.com/ImInso/tiktok-on-death/releases/latest/download/tiktok.exe)** (Windows 10/11, nothing to install)

1. Set League to **Borderless** in its video settings.
2. Run `tiktok.exe` and leave its window open. It isn't signed, so Windows may warn you: **More info**, then **Run anyway**.
3. Log in to TikTok the first time it pops up. It uses a separate copy of your default browser, so your normal tabs are never touched.

To stop, close its window or press Ctrl+C. Don't end it from Task Manager: if TikTok is muted at that moment, your browser can stay muted in the Windows volume mixer.

Tested with Firefox. Chrome, Edge and other Chromium-based browsers should work. Firefox-based ones such as Zen or LibreWolf probably won't.

## How it works

Once a second it asks League's own local API (`https://127.0.0.1:2999/liveclientdata`) whether you are dead. It doesn't read game memory or send any input to the game.

## Build it yourself

With the compiler that comes with Windows, in PowerShell:

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /optimize /out:tiktok.exe /r:System.Management.dll /r:System.Web.Extensions.dll tiktok.cs
```

`tiktok.exe --test` runs a self-check.

Not endorsed by or affiliated with Riot Games or TikTok.
