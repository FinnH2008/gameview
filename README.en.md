# Gameview

[Deutsch](README.md)

Turns a PC into a console: a fullscreen interface for all your installed games, fully usable with a controller. One native program file for Windows, Linux and macOS (C#/.NET, Avalonia), no browser inside and nothing to install.

![Home screen in the Gameview skin](docs/gameview-en.jpg)

Gameview’s own skin: every game is a narrow slit. The one you select opens up, and its name widens with it. Only what is open has color.

| Xbox style | PS5 style | PS4 style | Switch style |
|---|---|---|---|
| ![Xbox style](docs/xbox.jpg) | ![PS5 style](docs/ps5.jpg) | ![PS4 style](docs/ps4.jpg) | ![Switch style](docs/switch.jpg) |

The games in the pictures are made up (start option `--demo`), the artwork is public domain.

## What it does

- **Finds your games** from Steam, Epic Games, Xbox/Game Pass, GOG, Ubisoft Connect, EA App and Battle.net. Add others as an `.exe`, and retro games through installed emulators.
- **Five skins** with their own layout, menus, sounds and animations: Xbox, PS5, PS4 and Switch style, plus Gameview’s own.
- **Loads covers, backgrounds, descriptions and theme music** by itself.
- **Launches like a console:** Gameview stays in front until the game is really there (Windows).
- **Optimizes while you play** and puts everything back afterwards: power plan, background programs, game priority.
- **Quick menu in the game:** volume, audio output, FPS, temperature, screenshots and clips (Windows).
- **Trophies** from Steam and GOG, and from Epic after signing in. Xbox is built in but still needs an application ID from Microsoft.
- **Bluetooth and Wi-Fi**, storage, uninstalling and controller-as-mouse, all without leaving the couch.
- **Steam friends, Discord status, gallery, ambient mode and “Your Year”.**
- **Up to six profiles**, larger text, less motion.
- **DualSense:** adaptive triggers, motion, touchpad and light bar.
- **An introduction with a controller demo** that you play instead of read.

## Good to know

- Requires Windows 10 or 11 (64-bit), a current 64-bit Linux, or macOS.
- The files aren’t signed. If Windows SmartScreen warns you, choose “More info” › “Run anyway”. On a Mac, choose “Open Anyway” under System Settings › Privacy & Security.
- Linux and macOS haven’t been tried with real games yet. Windows games run through Proton or Wine there, and games with anti-cheat often don’t start.
- Gameview has no servers and no account of its own. It asks the Steam store and iTunes about your games by name and number, and GitHub for updates. You can turn this off in the settings.
- The language follows your system. Change it under Settings › Appearance, or start with `--lang=en`.

## Build

With the [.NET 10 SDK](https://dotnet.microsoft.com/download):

```
dotnet publish src/Gameview -c Release -r win-x64 -o publish
dotnet test
```

The code and its comments are in German. UI texts are wrapped in `T("…")`, their English versions are in [en.json](src/Gameview.Core/Lang/en.json).

## License

[MIT](LICENSE). Exceptions and third-party parts are listed in the [German README](README.md#lizenz). Gameview is not affiliated with Microsoft, Sony, Nintendo or any launcher.
