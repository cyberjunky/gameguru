# Changelog

All notable changes to GameGuru are listed here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).

## [0.1.1] - 2026-12-28

### Security

- Settings, recordings and what *Restore* puts back are now in a folder in `%ProgramData%\GameGuru` that only administrators can change. They were in `%LocalAppData%\GameGuru`, where any program in your account could change them and so make GameGuru do things with administrator rights.
- Your settings are taken over once. Apps, services and folders that you added to the lists yourself, and the Defender step, are not: the activity log names them, so you can check them and add them again. Earlier recordings stay in the old folder.
- *Restore* only changes the Windows settings that gaming mode changes, whatever its file says.
- Folder names are never read as PowerShell code, and Windows' own tools are started by their full path.

### Changed

- Limited mode (without administrator rights) has its own settings.
- Texts about gaming mode, the BF6 settings and the graphics card no longer describe one particular PC.

## [0.1.0] - 2026-12-23

First version.

- *Live monitor*: CPU, graphics card, graphics memory, memory, game frame times, system stalls, disk and network, every second, with what stands out in the last two minutes.
- *Resource hogs*: what uses the CPU, memory, disk and graphics card right now.
- *Stutter recorder*: records frame times and everything else during a session, and reports what lines up with the stutters (periodic stalls, frame-generation bursts, graphics memory overflow, processes that keep starting).
- *Gaming mode* with undo: closes background apps, pauses services and switches Windows to performance settings while you play. Turns on by itself when the game starts and restores when it closes.
- *BF6 settings*: two presets (*Best experience* and *Smooth*) for the Battlefield 6 settings file, and the NVIDIA driver profile for bf6.exe. The original file is kept as a backup.
- *System check*: Windows settings and drivers that are known to cause stutter.
- *Windows events*: power cuts, crashes and hardware errors from the Windows logs, explained, with search, a priority filter and *Clear logs* (with a backup).
- Starts with Windows in the notification area, with administrator rights and without a prompt.
- Setup installs and updates GameGuru. Settings, recordings and the gaming-mode state of the earlier GamerGuru builds are kept.
- A small card asks for a donation, first after 14 days. *Don't show again* ends it.
- *Settings → Updates*: *Check for updates* shows what is new and starts Setup. With *Check for updates every day* (off by default) a message on the *Live monitor* tells you about a new version. Nothing is installed without asking.
