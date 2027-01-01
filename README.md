<h1 align="center">AlienRig Companion</h1>
<p align="center">Keyboard lights, fans, power and a Windows cleanup for Alienware and Dell G laptops, in one small window.</p>

### DOWNLOAD THE ZIP AND EXTRACT: 
HERE [AlienRig Companion](https://github.com/EphemeralBurb/alienrig-companion/releases/tag/ARC_v1.0.0)

> [!WARNING]
> **This app is still in development and has been tested on very few devices.** So far it is only officially and fully verified on the M15 R7. The [other laptops](#laptops) use numbers that other open projects published, and haven't been extensively tested. Expect bugs, and use it at your own risk.

> [!NOTE]
> **Highly inspired by the work of [T-Troll](https://github.com/T-Troll) on [alien-tools](https://github.com/T-Troll/alien-tools)**, which also provided the light maps and packet formats of many of these keyboards. If you like this app, take a look at that project and give it a star. AlienRig Companion is a separate app, and T-Troll is not responsible for it.

One file, no installer, no drivers, no account, and no connection to the internet.

## A look at each page

### Overview

Temperatures, fan speeds, fan mode, processor boost and lights at a glance, with the controls you use most.

![The Overview page](docs/overview.png)

### Lighting

More than 20 styles for the keyboard: some react to your typing, some move and some stay still. You can change their colors and speed, paint each key, set a schedule, and show the temperature or the battery on the keys.

![The Lighting page](docs/lighting.png)

### Halo & Alienhead

The lights on the back. The halo and the alienhead can match the keys, keep a color of their own, follow the temperature or stay off. A theme changes the keys and both lights with one click.

![The Halo & Alienhead page](docs/halo.png)

### Cooling

Ready-made fan curves, a custom curve that you shape by dragging its points, and the fan modes built into the laptop.

![The Cooling page](docs/cooling.png)

### Power

Processor boost, a limit in watts for the CPU, battery health, a charge limit, and what changes by itself when you unplug the charger.

![The Power page](docs/power.png)

### Profiles

Fans, limits and lights together in one switch. Turn a profile on by hand, with its own key, or when a program opens.

![The Profiles page](docs/profiles.png)

### Activity

What is slowing the laptop down right now, and how much CPU, GPU, memory and battery each program uses.

![The Activity page](docs/activity.png)

### Optimize

Turns off services, startup apps and Windows options that you do not need, and explains each one. Every one of those changes is listed and can be undone. It also finds files that are safe to delete.

![The Optimize page](docs/optimize.png)

### Settings

A mini monitor with FPS that stays above your games, shortcuts, backups, sounds and the tutorial.

![The Settings page](docs/settings.png)

## Laptops

The app recognizes the laptop by itself. The fans need the thermal interface that Dell puts in the BIOS. The app asks it which fans and modes exist before it changes anything, and in any other computer it only shows readings.

| Lights | Laptops |
| --- | --- |
| Each key, and the rear lights | M15 R7 (verified), M15 R3, M15 R4, M16 R1, M16 R2, M17 R3, M17 R4, M17 R5, M18 R1, M18 R2, X17 R1, 16 Area-51, 18 Area-51, Area-51m R1, Area-51m R2 |
| Each key. You help the app to find the rear lights | M15 R2, X15 R1, X15 R2, X17 R2 |
| Each key | Dell G16 7630 |
| Keyboard in four zones, and the rear lights | M15 R1, M15 R6 |
| Keyboard in four zones | Dell G15 5510, 5511, 5515, 5520, 5525, 5530 and 5535, G7 7590, G5 5505 and 5590, G3 3590 |
| Keyboard in four zones, and the light bar | Dell G15 5521, G7 7500, G5 5500 |
| Not documented. You help the app to find them, one light at a time | M15 R5, M17 R1, M17 R2, X14, 16 Aurora, 16X Aurora, other Dell G3, G5, G15 and G16 |
| Not available yet | X16 R1, X16 R2 |

A keyboard with a light for each key that the app does not know is never touched until you choose **Try It**. The commands only change colors, and a restart undoes them.

If you try one of these laptops, please open an issue and say what worked.

## Install

1. Download the zip from **Releases** and extract it.
2. Open `AlienRig Companion.exe`. Windows asks for administrator permission, because fans and power limits need it.
3. A short tutorial opens the first time. You can skip any part of it, or all of it.

The file is not signed with a paid certificate, so Windows SmartScreen may say that it does not know the publisher. Compare the file with `SHA256SUMS.txt` from the same release before you choose **More info** and **Run anyway**:

```powershell
Get-FileHash ".\AlienRig Companion.exe"
```

It needs Windows 10 or 11 with .NET Framework 4.8, which current versions of Windows already include. Close other programs that control the fans or the lights, such as Alienware Command Center, while you use it.

## Uninstall

1. In **Optimize > Changes**, choose **Undo All** if you want your services and startup apps back, and turn off **Keep It Off**.
2. In **Settings**, turn off **Start With Windows**. If you use the charge limit, turn it off in **Power**.
3. Press **Quit**, and delete the program and these two folders: `%LocalAppData%\m15 Control` and `C:\Program Files\AlienRig Companion`.

## Privacy and security

- There is no code that connects to a network. A test looks for it in every build.
- Key presses only place the light on the keyboard. They are never saved.
- Settings and a small log stay on your computer.
- [SECURITY.md](SECURITY.md) lists what the app does with its administrator permission and how to report a problem.

## Build it yourself

No downloads are needed. Windows already has the compiler:

```powershell
.\build.ps1                      # AlienRig Companion.exe
.\build.ps1 -Demo                # build\demo.exe, with simulated hardware
.\build\demo.exe --test out.txt  # runs the tests and writes the results
```

`build-linux.sh` builds the same program on Linux with the .NET SDK and the .NET Framework 4.8 reference assemblies.

## License and credits

Made by EBurb. [MIT License](LICENSE).

This app is highly inspired by the work of T-Troll on [alien-tools](https://github.com/T-Troll/alien-tools). 

This project is made with love and with Claude.

The light maps and packet formats of the keyboards come from [T-Troll/alien-tools](https://github.com/T-Troll/alien-tools), [simoneanedda/alienware-rgb-studio](https://github.com/simoneanedda/alienware-rgb-studio) and [youmidianzi/ymcc](https://github.com/youmidianzi/ymcc). [OpenRGB](https://gitlab.com/CalcProgrammer1/OpenRGB) documents the zone numbers of some Dell G laptops, and the fan commands come from the [Linux kernel documentation](https://docs.kernel.org/wmi/devices/alienware-wmi.html). Their notices are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

This is an independent project. It is not made, endorsed or supported by Dell or Alienware. Alienware and Dell are trademarks of Dell Inc. Changing fans, power limits and services is at your own risk.
