[![GitHub Release][releases-shield]][releases]
[![GitHub Activity][commits-shield]][commits]
[![License][license-shield]](LICENSE)
![Project Maintenance][maintenance-shield]

[![Donate via PayPal](https://img.shields.io/badge/Donate-PayPal-blue.svg?style=for-the-badge&logo=paypal)](https://www.paypal.me/cyberjunkynl/)
[![Sponsor on GitHub](https://img.shields.io/badge/Sponsor-GitHub-red.svg?style=for-the-badge&logo=github)](https://github.com/sponsors/cyberjunky)

# GameGuru

<img src="src/GameGuru.App/Assets/AppIcon.png" width="96" align="right" alt="GameGuru">

**GameGuru** finds out why a game stutters on Windows 10 and 11, and fixes what it can. It measures every frame of the game and everything else on the PC at the same time, tells you what lines up with the stutters, switches Windows to gaming mode while you play, and tunes Battlefield 6.

- **Measures, then explains.** Frame times, whole-system stalls, CPU, graphics card, graphics memory, disk and network, every second, in plain language.
- **Everything can be undone.** Gaming mode records what it changes, and *Restore* puts it back. The BF6 settings file and the NVIDIA profile keep a backup.
- **Anti-cheat safe.** Frame times come from Windows' own graphics events; the game itself is never touched.

![Live monitor: frame times, CPU, graphics card, memory, disk and network, and what stands out](docs/screenshots/monitor.png)

| Stutter recorder | Gaming mode |
|---|---|
| ![Stutter recorder: a report that says what lines up with the stutters](docs/screenshots/recorder.png) | ![Gaming mode: what it changes, step by step](docs/screenshots/gaming.png) |

![Resource hogs: what uses the CPU, memory, disk and graphics card right now](docs/screenshots/hogs.png)

## Install

Download **GameGuruSetup.exe** from the [latest release](https://github.com/cyberjunky/gameguru/releases/latest) and open it. If Windows shows *Windows protected your PC*, click **More info** and then **Run anyway**: GameGuru is signed with its own certificate, which Windows does not know.

Setup asks for administrator rights, downloads the version for your computer (x64 or ARM64), checks its signature, trusts the certificate and installs the package. Run it from an account that is an administrator: Windows installs the app for the account that confirms the prompt.

GameGuru itself asks for administrator rights when it starts: ETW tracing (frame times, process starts), services, power settings and the NVIDIA driver profile need them. Without them it runs in a limited mode. *Settings → Start with Windows* starts it in the notification area with those rights and without a prompt.

- **Update:** use *Settings → Updates → Check for updates*, or open Setup again. With *Check for updates every day* (off by default) the *Live monitor* tells you about a new version. Nothing is installed without asking.
- **Remove:** turn gaming mode off first (*Restore normal*), then use *Settings → Apps* in Windows. Your settings and recordings stay in `%ProgramData%\GameGuru` (limited mode: `%LocalAppData%\GameGuru`); delete those folders if you do not need them any more.
- **Scripts:** `GameGuruSetup.exe /quiet` installs or updates without a window.
- **Hardware sensors:** CPU temperature and fans need the PawnIO driver (`winget install namazso.PawnIO`). Everything else works without it.

## What it does

| Page | |
|---|---|
| **Live monitor** | CPU, graphics card, graphics memory, memory, game frame times, system stalls, disk and network, with what stands out in the last two minutes. |
| **Resource hogs** | What uses the CPU, memory, disk and graphics card right now. |
| **Stutter recorder** | Records a session and reports what lines up with the stutters: periodic stalls, frame-generation bursts, graphics memory spilling into RAM, thermal and power limits, processes that keep starting. |
| **Gaming mode** | Closes background apps, pauses services, sets the power plan and Windows game settings, and raises the game's priority. Turns on when the game starts and restores 15 seconds after it closes. |
| **BF6 settings** | Two presets for the Battlefield 6 settings file: *Best experience* (CPU-heavy settings at Medium, GPU settings at Ultra, blur effects off, frame generation off, a frame cap just below the refresh rate) and *Smooth*. Plus the NVIDIA driver profile for bf6.exe. |
| **System check** | Windows settings and drivers that are known to cause stutter. |
| **Windows events** | Power cuts, crashes and hardware errors from the Windows logs, explained, with search and a priority filter. *Clear logs* saves a backup first. |

Other games work too: set the game's process name in *Settings*. The BF6 presets were made for a PC where the CPU is the limit and the graphics card has headroom; check them against your own Stutter recorder results.

## Command line

Each switch runs without a window and writes a text file to the data folder (shown in *Settings*).

| Switch | |
|---|---|
| `--selftest` | All collectors for 8 seconds → `selftest.txt` |
| `--reanalyze <session folder>` | The analysis again on a recording → `report-reanalyzed.txt` in that folder |
| `--apply-recommended`, `--apply-best` | The Smooth or Best experience BF6 preset and the NVIDIA profile → `apply-result.txt` |
| `--events-test` | Power and hardware events of the last 45 days → `events-test.txt` |
| `--nv-dump`, `--watch-test`, `--present-test`, `--trace-test` | Driver and ETW diagnostics |
| `--page <name>`, `--minimized`, `--no-elevate` | Open on a page (`monitor`, `hogs`, `recorder`, `gaming`, `bf6`, `check`, `events`, `settings`), start in the notification area, or skip the administrator prompt |

## Building from source

You need the [.NET 11 SDK](https://dot.net).

```powershell
dotnet build GameGuru.slnx -p:Platform=x64
dotnet test --project tests/GameGuru.Core.Tests -p:Platform=x64
.\publish.ps1                 # artifacts\publish\win-x64, with everything included; -Runtime all for x64 and ARM64
.\msix.ps1                    # signed package from that folder; add -Publish to run publish.ps1 first
.\msix.ps1 -Install           # also install it on this computer
```

In a Debug build, `GameGuru.exe --demo monitor picture.png` makes the screenshots (also `hogs`, `recorder` and `gaming`). They show a made-up PC and game.

### Making a release

Releases are signed with the certificate whose thumbprint is in `Directory.Build.props`. The release workflow reads it from the GitHub secrets `SIGNING_PFX` (the .pfx file as base64) and `SIGNING_PASSWORD`. Keep a copy of the .pfx file safe outside the repository: installed copies only accept updates signed with it.

For each release: set `<Version>` in `Directory.Build.props`, add a section to `CHANGELOG.md`, and push a tag such as `v0.1.0`. The [release workflow](.github/workflows/release.yml) does the rest. `.\msix.ps1 -Runtime all -Publish` makes the same files on your own computer, signed with a certificate of its own that it creates the first time.

| | |
|---|---|
| `src/GameGuru.Core` | Measuring, analysis, gaming mode, BF6 and NVIDIA settings |
| `src/GameGuru.App` | The WinUI 3 app |
| `src/GameGuru.Setup` | GameGuruSetup.exe |

## Security

What GameGuru does with administrator rights, what it sends and how to report a vulnerability is in [SECURITY.md](SECURITY.md).

## Support This Project

If you find GameGuru useful, please consider supporting its development:

[![Donate via PayPal](https://img.shields.io/badge/Donate-PayPal-blue.svg?style=for-the-badge&logo=paypal)](https://www.paypal.me/cyberjunkynl/)
[![Sponsor on GitHub](https://img.shields.io/badge/Sponsor-GitHub-red.svg?style=for-the-badge&logo=github)](https://github.com/sponsors/cyberjunky)

- Star this repository
- [Report issues](https://github.com/cyberjunky/gameguru/issues)
- Share it with other gamers

GameGuru itself asks too, but rarely: a small card in the corner of the window, first 14 days after you start using it, and never while a game runs. *Maybe later* waits 30, 60 and then 90 days; *Don't show again* or a donation ends it.

## Community

Questions, ideas or just want to chat? Join The Junkyard on Discord:

<a href="https://discord.gg/hUBQxRhJCU">
  <img src="https://raw.githubusercontent.com/cyberjunky/cyberjunky/main/assets/junkyard-discord.svg"
       alt="Join The Junkyard on Discord" width="600">
</a>

## Credits

Hardware sensors come from [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor), ETW tracing from [TraceEvent](https://github.com/microsoft/perfview).

## License

This project is licensed under the MIT License — see the [LICENSE](LICENSE) file for details.

GameGuru is independent and not affiliated with or endorsed by Electronic Arts or NVIDIA. Battlefield is a trademark of Electronic Arts Inc. and NVIDIA is a trademark of NVIDIA Corporation.

---

[releases-shield]: https://img.shields.io/github/release/cyberjunky/gameguru.svg?style=for-the-badge
[releases]: https://github.com/cyberjunky/gameguru/releases
[commits-shield]: https://img.shields.io/github/commit-activity/y/cyberjunky/gameguru.svg?style=for-the-badge
[commits]: https://github.com/cyberjunky/gameguru/commits/main
[license-shield]: https://img.shields.io/github/license/cyberjunky/gameguru.svg?style=for-the-badge
[maintenance-shield]: https://img.shields.io/badge/maintainer-cyberjunky-blue.svg?style=for-the-badge
