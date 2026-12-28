# J's Simple Tool

A small Windows desktop tool I made for myself. It starts a BetterGI "one dragon" run for you, watches its logs until it finishes, and then shuts the PC down, restores sound, or turns the screen back on according to your settings. It also handles scheduled shifts, Miyoushe community check-ins (via a plugin), run history, and launching at Windows sign-in.

- Version: v2 `v0.5` (in-app version `v0.5.0`)
- Platform: Windows 10 / 11 x64 (self-contained single-file exe, no .NET install needed)
- Download: [GitHub Releases](https://github.com/laopiaoke/J-Simple-Tool/releases)

## Layout

There is a single main window with 5 top-level items in the left sidebar. Clicking an item switches the right pane in place; there are no secondary windows and no window-placement modes.

- Tonight: big Start button, status, next shift, post-run actions, and recent activity.
- Schedule (定时排班): one merged table for all daily and custom start times.
- Miyoushe: an auto check-in toggle, account status, and inline QR code login inside the page.
- Records: run history, alert records, and schedule triggers.
- Settings: theme, launch at Windows sign-in, stuck-run minutes, and version info.

## Brand color and themes

The brand accent is electric violet: `#7C3AED` on the dark theme and `#6D28D9` on the light theme, with white text on primary buttons. The selected sidebar item uses a soft violet background and a violet left bar. Dark mode is the default; change it under Settings with Dark, Light, or Follow Windows.

![Tonight view](https://media.githubusercontent.com/media/laopiaoke/J-Simple-Tool/main/docs/proto/ui-v04-tonight.png)

## Interactions

- Every switch is a labeled capsule toggle on the right of its description. Changes are saved to disk immediately.
- Numeric inputs commit on Enter or focus loss.
- Inline QR login never blocks navigation: you can switch to other sidebar pages while the code is active and cancel it anytime.
- Destructive actions (deleting a shift, logging out) require a second click within 5 seconds.
- Closing the main window (`×`) minimizes the app to the system tray and keeps it running in the background. Left-click the tray icon to show the main window. The tray right-click menu has Show main window, Startup toggle, and Exit. The only two ways to truly exit the process are tray menu Exit and the bottom-left Exit button; both stop timers, cancel login sessions, and exit with code 0. A Settings option "Minimize to tray on startup" (off by default) makes Windows logon auto-start (`--autostart`) launch straight into the tray while manual launches still show the main window.

## Getting started

1. Download and extract `JSimpleTool-v2-v0.5-win-x64.zip` from Releases, then run `JSimpleTool.exe`.
2. BetterGI location: the default path is `C:\APP\BetterGI\BetterGI.exe`. If BetterGI lives elsewhere, set the user environment variable `DRAGONBUTLER_BGI_EXE` to the full path of `BetterGI.exe` and reopen the app. By default it runs whichever one-dragon configuration is currently selected in BetterGI.
3. Configure daily start times on the Schedule page, or click Start on Tonight.
4. For Miyoushe check-ins, install the plugin by placing `plugin-miyoushe-0.1.2.zip`, its `.sha256` and `.sig` files, and the extracted `Miyoushe.Plugin.dll` into `%LOCALAPPDATA%\DragonButler\v2\plugins\miyoushe\`, restart the app, and scan the QR code on the Miyoushe page.

Settings and logs live in `%LOCALAPPDATA%\DragonButler\v2\`. Schedules and auto check-in only run while the PC is awake and the app stays open.

Personal project: no promise of ongoing updates, and no promise it behaves on someone else's machine. If something breaks I will try to fix it, but I make no commitments.
