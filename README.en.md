# Pixel Buds for Windows

[Русский](README.md)

A tray app for Google Pixel Buds Pro 2. It shows the battery of the case and each earbud, switches noise control, sets up the equalizer and gestures, and connects the earbuds by itself when they're near the computer.

Unofficial and not affiliated with Google. Available in English and Russian.

![Main window, equalizer, and dark theme](docs/screens.en.png)

## Features

- **A card when you open the case.** The case, both earbuds, and their battery levels appear in the corner of the screen. You don't have to take the earbuds out.
- **A live picture.** The lid opens and closes, the earbuds fly out of the case and back in along with the real ones, and the light glows just as it does on the case.
- **Auto-connect** when the earbuds are nearby. You choose the distance: up close, about 1 meter, about 3 meters, or any.
- **Noise control:** noise cancellation, adaptive, transparency, and off, in the window and in the tray menu.
- **Sound:** an equalizer with six presets and your own setting, balance, mono audio, volume EQ, and conversation detection.
- **Controls:** taps, press and hold, head gestures, and tap to mute.
- **Multipoint** and a button that switches the audio to this PC.
- **Find earbuds** by a loud sound in the left or right one.
- **Hearing wellness:** current loudness, and exposure for the day and the week.
- **Notifications** when the battery drops to 20% and 10%.
- **Light and dark themes** that follow Windows, and five colors to match your earbuds.
- **One-click updates.** Once a day, the app checks whether a new version is out.
- **English and Russian.** The app follows your Windows language, and you can pick the other one in the settings.

<img src="docs/card.en.gif" width="360" alt="The card: the case opens, the earbuds fly out and back in, the case closes">

## Requirements

- Windows 11, 64-bit. Not tested on Windows 10.
- Bluetooth. For the card to appear when the case opens, the adapter must receive Bluetooth 5 extended advertisements.
- Pixel Buds Pro 2. Other models haven't been tested. The app hides settings that your earbuds don't have.

## Installation

1. Download `PixelBuds.exe` from the [latest release](https://github.com/markovavia/pixel-buds-windows/releases/latest). This single file is the whole app.
2. Run it. The app isn't signed, so Windows may warn that it doesn't recognize it: select **More info → Run anyway**.
3. Select **Install**. The app copies itself to a permanent folder and appears in the Start menu. It doesn't need administrator rights, and you can delete the downloaded file. You can also skip installing: then put the file in the folder where it will stay. Either way, the app will start with Windows.
4. If the earbuds aren't paired with the computer yet, put them in the case, open the lid, and hold the case button for 3 seconds. Then select **PC connection → Find and pair** in the app.

If you'd rather not run a ready-made file, [build it yourself](#building) with one command. A Microsoft Store version is on the way.

If you renamed your earbuds, choose them at the bottom of the **PC connection** page. If the app isn't installed and you moved `PixelBuds.exe`, run it once from the new folder so that Windows starts it from there.

**To update,** wait until the app tells you about a new version, then select **Update** in its window. Your settings stay. To check yourself or to turn the daily check off, go to the **App** section in the settings. The app only takes published releases from this repository and verifies the file's checksum.

**To uninstall,** open **Settings → Apps → Installed apps**, find Pixel Buds for Windows, and select **Uninstall**. This also deletes the app's settings and log. If you didn't install it, turn off **PC connection → Start with Windows**, choose **Exit** in the tray menu, then delete `PixelBuds.exe` and the folder `%LOCALAPPDATA%\PixelBudsPC`.

## How it works

- **You open the case near the computer.** The card appears in the lower-right corner in one to three seconds, and the battery levels follow in another two or three. When you take an earbud out or put it back, the card shows the same, and comes back if it was already gone. Close the case, and the card shows that too, then goes away. To turn it off, use **PC connection → Card when the case opens**.
- **The earbuds connect while they're still in the open case,** and Windows may switch the audio to them. It switches back when you close the case. To keep the card but not connect the earbuds from the case, turn off **Connect automatically**. The card will then show the last known battery levels.
- **The main window** opens when you click the tray icon or the card. It opens by itself only until the earbuds are paired.

| Page | What's there |
|---|---|
| Home | battery, noise control, switching the audio to this PC |
| Sound | conversation detection, eartip seal check, equalizer, balance, mono audio |
| Controls | taps, press and hold, head gestures, tap to mute |
| Find earbuds | a loud sound in the left or right one |
| Hearing wellness | loudness and weekly exposure, volume notifications |
| PC connection | auto-connect, distance, startup, the card, pairing |
| Settings (the gear) | in-ear detection, multipoint, bedtime mode, case sounds, earbud color, language, updates, firmware |

Until the earbuds are paired, the **PC connection** page also has **See a demo**: the same window with simulated earbuds.

## What has been tested

On real Pixel Buds Pro 2: pairing, auto-connect, battery, the card when the case opens, noise control, the eartip seal check, and multipoint.

The other settings are written in the same way, but so far they've been tested only on the built-in simulator. The same goes for the find sound, **Switch audio to this PC**, and the live picture on the card.

## Troubleshooting

- **No card.** It isn't shown over full-screen games and presentations, or while the main window is open. The reason is in the log, which is in Russian. If the log has no line «Кейс открыли» (case opened), the signal from the case is too weak: choose a longer distance in **PC connection → Connection distance**.
- **The card appeared, but you didn't open your case.** Someone nearby opened the same one: the signal doesn't tell whose case it is.
- **No tray icon.** Windows 11 hides new icons under the ^ arrow next to the clock. Drag it from there to the taskbar.
- **"Pairing lost".** The earbuds no longer recognize this computer, for example after a reset. Select **Pair again**: the old pairing is removed automatically.
- **The earbuds don't connect by themselves.** While other Bluetooth headphones or a speaker are connected to the computer, the app doesn't take the audio away from them. Earbuds in a closed case don't respond.

## Not included

- **Spatial audio and head tracking.** The phone processes the sound; the earbuds only report movements.
- **Gemini, live translation, and firmware updates.** They work through Google's apps on the phone.

## Privacy

The app collects nothing. It talks to the earbuds over Bluetooth and goes online only for updates: once a day it asks GitHub for the number of the latest version. You can turn this off. Its settings and log stay on your computer in `%LOCALAPPDATA%\PixelBudsPC`. See the [privacy policy](PRIVACY.md) for details.

Before you share the log, a `--diag` report, or a screenshot, remove personal details. The name of the earbuds often contains the owner's name, the report lists the names and addresses of all your Bluetooth devices, and the bottom of the settings page shows serial numbers.

## Development

C# 5, WPF, and .NET Framework 4.8, which is part of Windows. No third-party libraries. Comments in the code and the log are in Russian.

### Building

There's nothing to install: the compiler is part of Windows. Download the code (**Code → Download ZIP**), unpack it, open a terminal in that folder, and run:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This creates `PixelBuds.exe`. If the app is already running, close it first, otherwise the file is in use.

GitHub builds and tests every change, including the Microsoft Store package. A tag like `v1.0.0` prepares a draft release.

### Command line

| Option | What it does |
|---|---|
| `--tray` | quiet start: straight to the tray, no card (used by startup) |
| `--demo` | simulated earbuds instead of real ones |
| `--selftest selftest.txt [part]` | self-test of the protocol, logic, and layout: part 1 to 9, or all of them if omitted. Part 5 needs Bluetooth turned on |
| `--render shots en` | screenshots of all pages into the `shots` folder; without `en`, in Russian |
| `--diag diag.txt` | what Windows knows about the earbuds; connects nothing |

### Files

| File | What's in it |
|---|---|
| `src/Protocol.cs` | protobuf, HDLC frames, pw_rpc packets |
| `src/Maestro.cs` | earbud settings and battery, the find sound |
| `src/Bluetooth.cs` | Bluetooth in Windows: channels, audio, signals from the case, pairing |
| `src/AutoConnect.cs` | when to connect and when to show the card |
| `src/Controller.cs` | ties everything together |
| `src/Flyout.cs`, `src/Controls.cs`, `src/Symbols.cs` | windows, controls, icons |
| `src/Lang.cs` | language choice. Both texts sit side by side where they're shown: `L.T("Звук", "Sound")` |
| `src/Program.cs`, `src/Storage.cs` | startup, tray, settings, log |
| `src/Store.cs`, `store` | the Microsoft Store version |
| `src/Fake.cs`, `src/Tests.cs` | simulator and self-test |

Spacing, sizes, fonts, and colors are set once, in `Dim`, `Typo`, and `Theme` in `src/Controls.cs`. The self-test makes sure that the pages follow them.

## License

[MIT](LICENSE). The protocol is documented by [qzed/pbpctrl](https://github.com/qzed/pbpctrl), and the icons are [Material Symbols](https://github.com/google/material-design-icons). Their licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Google, Pixel, and Pixel Buds are trademarks of Google LLC. This project isn't affiliated with or endorsed by Google.
