# Pixel Buds for Windows

[Русский](README.md)

A tray app for Google Pixel Buds Pro 2. It shows the battery of the case and of each bud, switches noise control, sets up the equalizer and gestures, and connects the buds by itself when they are near the computer.

Unofficial and not affiliated with Google. **The app's interface is in Russian only for now.**

![Main window, equalizer and dark theme](docs/screens.png)

## Features

- **A card when you open the case.** The case, both buds and their battery levels appear in the corner of the screen. You don't have to take the buds out.
- **Auto-connect** when the buds are nearby. You choose the distance: right next to the PC, about 1 m, about 3 m or any.
- **Noise control:** noise cancellation, adaptive, transparency and off, in the window and in the tray menu.
- **Sound:** an equalizer with six presets and your own setting, balance, mono, volume EQ, conversation detection.
- **Controls:** touch, press and hold, head gestures, tap to mute the microphone.
- **Multipoint** and a button that moves the audio to this computer.
- **Find my buds** with a loud sound in the left or the right one.
- **Hearing wellness:** current volume and exposure for the day and the week.
- **Notifications** when the battery drops to 20% and 10%.
- **Light and dark themes** that follow Windows, and five colors to match your buds.

<img src="docs/card.png" width="360" alt="Card with the battery of the case and both buds">

## Requirements

- Windows 11, 64-bit. Not tested on Windows 10.
- Bluetooth. For the card to appear when the case opens, the adapter must receive Bluetooth 5 extended advertisements.
- Pixel Buds Pro 2. Other models are not tested. Settings that your buds don't have are hidden.

## Installation

1. Download the code: **Code → Download ZIP**. Unpack it into the folder where the app will stay.
2. Open a terminal in that folder and build the app. There is nothing to install, the compiler is part of Windows.

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\build.ps1
   ```

3. Run the new `PixelBuds.exe`. This single file is the whole app. On the first run it turns on starting with Windows.
4. If the buds are not paired with the computer yet, put them in the case, open the lid and hold the case button for 3 seconds. Then choose **Подключение к ПК** (Connection to PC) **→ Найти и сопрячь** (Find and pair).

If you renamed the buds, pick them at the bottom of the same page. If you moved `PixelBuds.exe`, run it once from the new folder so that Windows starts it from there.

**To uninstall,** turn off **Подключение к ПК → Запускать вместе с Windows** (Start with Windows), choose **Выход** (Exit) in the tray menu, then delete `PixelBuds.exe` and the folder `%LOCALAPPDATA%\PixelBudsPC`.

## What has been tested

On real Pixel Buds Pro 2: pairing, auto-connect, battery, the card when the case opens, noise control and multipoint.

The other settings are written in the same way, but so far they have been tested only on the built-in simulator. The same goes for the find sound and the button that moves the audio to this computer.

The **eartip fit test** has been reworked, but the new version has not been tried on real buds yet. The previous one gave no result.

## Not included

- **Spatial audio and head tracking.** The phone processes the sound, the buds only report movements.
- **Gemini, live translation and firmware updates.** They work through Google's apps on the phone.

## Privacy

The app never goes online and sends nothing anywhere: it talks only to the buds over Bluetooth. Its settings and log stay on your computer in `%LOCALAPPDATA%\PixelBudsPC`.

Before you share the log, a `--diag` report or a screenshot, remove personal details. The name of the buds often contains the owner's name, the report lists the names and addresses of all your Bluetooth devices, and the bottom of the settings page shows serial numbers.

## Development

C# 5, WPF and .NET Framework 4.8, which is part of Windows. No third-party libraries. Close the app before building, otherwise the file is in use.

| Option | What it does |
|---|---|
| `--tray` | quiet start: straight to the tray, no card (used by autostart) |
| `--demo` | simulated buds instead of real ones |
| `--selftest selftest.txt [part]` | self-test of the protocol, logic and layout; part 1 to 7, all of them if omitted. Part 5 needs Bluetooth turned on |
| `--render shots` | screenshots of all pages into the `shots` folder |
| `--diag diag.txt` | what Windows knows about the buds; connects nothing |

The files are described in the [Russian README](README.md#для-разработчиков). Comments in the code are in Russian.

## License

[MIT](LICENSE). The protocol is documented by [qzed/pbpctrl](https://github.com/qzed/pbpctrl), the icons are [Material Symbols](https://github.com/google/material-design-icons). Their licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Google, Pixel and Pixel Buds are trademarks of Google LLC. This project is not affiliated with or endorsed by Google.
