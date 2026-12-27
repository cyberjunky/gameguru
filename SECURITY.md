# Security Policy

## Reporting a Vulnerability

If you discover a security vulnerability in GameGuru, please report it privately with a security advisory on the
project's GitHub repository (*Security → Report a vulnerability*).

**Please do NOT open a public issue for security vulnerabilities.** Include the GameGuru version (*Settings → About*),
your Windows version and the steps to reproduce. Remove names and paths you do not want to share from logs and recordings.

Only the latest release receives security fixes.

## Security Considerations

- **GameGuru runs with administrator rights** when you accept the Windows prompt. Frame times (ETW tracing), pausing
  services, power settings and the NVIDIA driver profile need them. Without them it runs in a limited mode.
- **Other programs in your account can influence it.** Its settings are in `%LocalAppData%\GameGuru`, which every program
  that runs as you can change, and GameGuru acts on them with administrator rights. It does not protect you from
  malicious software that already runs in your account.
- **Start with Windows**, only when you switch it on, is a scheduled task that starts GameGuru with administrator rights
  and without a prompt when you sign in.
- **Gaming mode** closes the apps and pauses the services on its lists and changes Windows settings, including Windows
  Update and search indexing while you play. *Restore* undoes what it recorded; closed apps are not started again.
- **Microsoft Defender stays on.** An optional step, off by default, stops it from scanning the game folder and the NVIDIA
  shader cache while gaming mode is on. *Restore* removes those exclusions.
- **The game itself is not touched.** Frame times come from Windows' own graphics events: nothing is injected into the
  game and its memory is not read. GameGuru changes the Battlefield 6 settings file only when you ask, and keeps the original.
  Raising the game's priority is an optional step, off by default.
- **Recordings stay on this computer.** They contain the names of programs that ran during the recording. Look through
  them before you share them.
- **Network.** To measure the connection, GameGuru pings your router and `1.1.1.1` (you can choose another address) every
  second. The update check asks GitHub for the latest release, only when you click it or switched on the daily check.
  There is no telemetry.
- **Updates.** The downloaded Setup is started only when its signature is intact and made with GameGuru's certificate.
  Setup runs as administrator, checks the package the same way, and adds that certificate to *Local Computer → Trusted
  People*.
- **CPU temperature and fans** need the separate PawnIO driver, which GameGuru does not install.
