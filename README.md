<img src="assets/generated/icon-256.png" width="96" alt="">

# Pixelwright

A small Windows tray app that protects OLED displays from burn-in. **In development, there is no release yet.**

When nobody uses the computer, Pixelwright first dims the picture and then covers it with a completely black window. Black OLED pixels do not emit light. For Windows the display stays on, so the computer keeps working.

Pixelwright reduces the risk of burn-in. It cannot rule it out and cannot undo existing damage. **Black does not mean locked:** anyone can wake the display.

No telemetry, no account, no administrator rights.

## Building

Requires the .NET 10 SDK and the Visual Studio C++ build tools (for Native AOT).

```powershell
dotnet run --project tests/Pixelwright.Core.Tests
dotnet publish src/Pixelwright.Agent -c Release -r win-x64 -o artifacts/x64
build/Test-Agent.ps1     # on the real screen, turns it dark for some seconds
build/Test-Picture.ps1
```

- `--test-timings` uses seconds instead of minutes, `--evidence` checks the black screen every minute and writes the result to `%LOCALAPPDATA%\Pixelwright\pixelwright.log`.
- `--kill` ends a running copy at once.

[Decisions](docs/decisions.md) · [MIT license](LICENSE)

## Contact

[contact@nicolux2006.at](mailto:contact@nicolux2006.at)
