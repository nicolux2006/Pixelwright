<img src="assets/generated/icon-256.png" width="96" alt="">

# Pixelwright

A small Windows tray app that protects OLED displays from burn-in, also when the computer runs unattended for hours.

When nobody uses the computer, Pixelwright first dims the picture and then covers it with a completely black window. Black OLED pixels do not emit light. For Windows the display stays on, so the computer keeps working. The first key or mouse movement brings the picture back.

Pixelwright reduces the risk of burn-in. It cannot rule it out and cannot undo existing damage.

**Black does not mean locked:** anyone can wake the display. If you want, Pixelwright also locks Windows when it turns the display black. The lock screen itself stays visible until Windows turns the display off.

No telemetry, no account. The only network access is the daily update check on GitHub, which you can turn off.

<img src="docs/images/overview.png" width="700" alt="Overview page of the settings window">

## What it does

| When | What happens |
|---|---|
| 2 minutes without input | The picture is dimmed to 30 % |
| 5 minutes without input | The display turns black, the mouse pointer disappears |
| The mouse stays away from the taskbar for 10 seconds | The taskbar is dimmed to 50 % |
| A video is running | The display stays on |

- All times and strengths can be changed, every part can be turned off, and there can be other times on battery.
- You choose which displays are protected. Windows does not reliably tell which ones are OLED, so only a built-in display is preselected.
- While black, the first key or click only wakes the display and does not reach the program below.
- Programs can be added as exceptions, and a keyboard shortcut can turn the display black at once.
- Pixelwright changes neither the power plan nor the brightness. If it crashes, the black window disappears and nothing has to be restored.
- To detect a video it compares a few coarse samples of the picture in memory. They are never stored or sent.

Pixelwright does not keep the computer awake. If it goes to standby while unattended, change that in the Windows settings.

<img src="docs/images/protection.png" width="700" alt="Protection page of the settings window">

## Installing

Windows 10 (2004) or later. Download from the [latest release](https://github.com/nicolux2006/Pixelwright/releases/latest):

- **`Pixelwright-Setup-x64.exe`** (or `arm64`) asks how you want to use it:
  - **Only for me:** no administrator rights, updates install by themselves.
  - **For all users:** installs into Program Files. Needs administrator rights, also for each update. Everybody has their own settings and starts it without administrator rights.
  - **Portable:** only copies the program into a folder.
- **`Pixelwright-Portable-x64.zip`** is the portable copy without an installer. Portable copies also update by themselves.

The files are not signed with a Windows certificate. SmartScreen may therefore warn you; choose **More info → Run anyway**. Updates are checked with Pixelwright's own signature before they are installed. If a new version does not start, the previous one is restored.

The arm64 version is built automatically but has not been tested on a device yet.

### Unattended installation

Use `/VERYSILENT` with `/CURRENTUSER`, `/ALLUSERS` or `/PORTABLE=1 /DIR="C:\Folder"`. For management tools:

```
Pixelwright-Setup-x64.exe /VERYSILENT /ALLUSERS
```

Copies running for signed-in users are ended and started again. This has not been tested with the system account yet, so try it on one computer first. Each user opens Pixelwright once from the start menu to finish the setup; nothing is protected before that.

## Building

Requires the .NET 10 SDK, the Visual Studio C++ build tools (for Native AOT) and, for the installer, Inno Setup 6.

```powershell
dotnet run --project tests/Pixelwright.Core.Tests
build/Build-Release.ps1 -Arch x64
build/Build-App.ps1        # only the programs, for the tests below
build/Test-Agent.ps1       # on the real screen, turns it dark for some seconds
build/Test-Settings.ps1
```

- `--evidence` checks the black screen every minute and writes the result to `%LOCALAPPDATA%\Pixelwright\pixelwright.log`.
- `--kill` ends a running copy at once.

[Decisions](docs/decisions.md) · [Releasing](docs/releasing.md) · [MIT license](LICENSE)

## Contact

[contact@nicolux2006.at](mailto:contact@nicolux2006.at)
