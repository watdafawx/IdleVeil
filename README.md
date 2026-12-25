# IdleVeil

Burn-in protection for OLED screens that stays out of your way.

IdleVeil shows a screensaver-style animation (Matrix rain, Starfield, Aurora, Fire, Snow, Game of Life, Plasma and more, or plain black) when your PC has been idle for a while, and can turn an OLED monitor off for real. Unlike the built-in Windows screensaver, it **doesn't switch to a separate desktop**, so anything running in the background keeps working: remote-control tools, game streaming (Sunshine, Parsec, Moonlight), automation, and AI agents that drive the desktop.

## Features

- **Invisible to screen capture.** Screenshots, recordings and streams see your desktop, not the animation. Only the physical screen shows it.
- **Never steals focus.** Clicks pass straight through, and keyboard focus stays where it was.
- **Only real input counts.** Clicks and keystrokes injected by AI agents and automation tools don't keep the screen awake (this can be turned off for remote-control tools like Parsec or Sunshine).
- **Controllers count as input** (Xbox pads, and other pads mapped through Steam Input or DS4Windows).
- **Turns an OLED off for real.** After the animation has shown for a while it can turn off any number of screens, two ways: a **normal standby** sent to each monitor over DDC/CI (the same command its power button uses, so the desktop never moves) or, as an option, **detaching** them from the desktop, where the monitor sees "no signal", can't be woken by anything in Windows, and OLEDs run their pixel cleaning. Input brings them back, with your windows where they were.
- **Respects fullscreen apps.** It stays off while a fullscreen game or video is in front, and (with **Always**) while any windowed app asks Windows to keep the display on.
- **Per-app exceptions.** Never shows while chosen apps (e.g. a game you watch AFK) are focused.
- **Hides the mouse cursor** while the animation is showing (optional).
- **A settings window** with live previews of every scene, a to-scale map of your monitors, and every option in one place. The tray icon stays small: Show now, Pause, Settings and Exit.
- **Updates itself** from GitHub releases, with every download checked against the release's SHA-256 checksums.
- **Tiny and dependency-free:** a ~35 KB exe using the .NET Framework that's already part of Windows 10 and 11.

## Install

Download `IdleVeil-Setup-<version>.exe` from the [releases page](https://github.com/watdafawx/IdleVeil/releases/latest) and run it. No admin rights needed.

The installer:

- installs to `%LOCALAPPDATA%\Programs\IdleVeil` (for your user only)
- adds a Start menu shortcut (and a desktop shortcut if you tick the box)
- can set IdleVeil to **start with Windows** (ticked by default)
- adds IdleVeil to **Settings > Apps > Installed apps**, so you can uninstall it from there

Running a newer installer over an existing install updates it in place and keeps your settings.

**Portable option:** download `IdleVeil-<version>-portable.zip`, unzip it anywhere, and run `IdleVeil.exe`. To keep settings next to the exe instead of in `%APPDATA%`, create an empty `IdleVeil.ini` file beside it.

> Windows SmartScreen may warn about an unrecognized app the first time, because the installer isn't code-signed. Click **More info > Run anyway**.

## Using it

IdleVeil lives in the system tray (you may need to click the `^` arrow to see it). Right-click the icon for:

| Menu item | What it does |
| --- | --- |
| **Show now** | Starts the animation right away |
| **Pause** | Stop it from appearing for 30 minutes, 1 hour, 2 hours, or until you resume it |
| **Settings...** | Opens the settings window (double-clicking the icon does the same) |
| **Exit** | Quit IdleVeil |

Move the mouse or press any key to dismiss the animation.

### Settings window

![The IdleVeil settings window, Scenes page](docs/settings-window.png)

Everything else is set in the settings window. Changes apply at once (there's no OK button), and the tray menu always matches it. **Preview** at the bottom left shows the real animation with your current settings; move the mouse to end it. Opening Settings again, or running `IdleVeil.exe --settings`, brings the open window to the front.

| Page | What's on it |
| --- | --- |
| **Scenes** | Live previews of every scene, grouped into Ambient, Music visualizers, Clocks and Classic (a note marks the scenes that react to sound). Click one to always show it, or pick **Random** and tick which scenes it may choose from. Music visualizers only join Random while something is playing |
| **Screens** | A to-scale map of your monitors with their names, resolutions and a live preview of what each will show. Choose **Span** (one scene composed across every screen: the map shows the real span picture, and **Clock screen** picks where a span clock sits, by default the largest non-OLED screen), **Each** (its own copy per screen), **Mirror** (the same picture everywhere) or **Per screen**, where clicking a monitor picks its scene. The monitor that gets turned off is marked |
| **Timing & OLED** | Idle time before it appears; which screens to turn off (tick any number) and after how long, and how they turn off (**Normal standby**, a DDC/CI power-off like the monitor's own button, or **Detach from desktop**, the old no-signal method so OLEDs can run their pixel refresh). Standby can also wait while an app asks Windows to keep the display on (the same thing `powercfg /requests` lists), and can name those apps with **gsudo** instead of running as admin. Whether a fullscreen app (a game or video) stops it (Fullscreen apps, Always — also honours windowed apps that ask Windows to keep the display on — or Never); hide cursor; ignore input injected by other apps |
| **Music** | Which visualizer Music mode shows while sound plays (one, or **Random** from a pool you tick; in Per screen mode each monitor can pick its own) and which clock when it's quiet; the **audio source** it listens to (the default output, the loudest device, or any playback or recording device, with live levels); **Sensitivity** (Low to Very high, with a live meter of what the visualizers get); a live "music detected" meter and a **Test** button (see [docs/music-scenes.md](docs/music-scenes.md)) |
| **Apps** | Apps that stop the animation while they're in front. Add them from a list of running apps (the app you used last is suggested) |
| **General** | Start with Windows, the GPU renderer (with its status, or why it fell back to GDI), automatic updates and **Check now**, the log and settings files, and About |

The previews only animate while the window is open and not minimized, and only the ones you can see. They use made-up audio unless something is actually playing.

### Tip: turn off the Windows screensaver

IdleVeil replaces it. In **Settings > Personalization > Lock screen > Screen saver**, set the screensaver to **(None)**. Otherwise Windows may switch to its own screensaver desktop, which can interrupt remote and streaming tools.

### Tip: Voicemeeter and other audio routing

By default the visualizers listen to Windows' default output. If your music goes through Voicemeeter (or another mixer), that may be the wrong device. Open **Settings > Music > Audio source**, play some music and watch the levels: pick the **Voicemeeter Input** (or AUX Input, VAIO3 Input) your player sends to, or a recording device such as **Voicemeeter Out B1** that carries your mix (often the cleanest). **Auto** follows whichever playback device is loudest. If the bars still barely move, turn **Sensitivity** up (Very high) on the same page. From a terminal, `IdleVeil.exe --audio-test` lists every device with its level.

## Controlling it from other programs

A running IdleVeil listens for these named events: `Local\IdleVeilShow` (show now) and `Local\IdleVeilPause` (pause until resumed, or resume). `Local\IdleVeilPaused` is set while it is paused.

## Command-line options

Settings chosen in the settings window are saved and take priority over these defaults.

```
IdleVeil.exe [options]

  --idle <seconds>             Idle time before the animation starts (default 300)
  --mode <id>                  Animation to show (default random): random, matrix,
                               mystify, starfield, aurora, spectrum, fireflies, fire,
                               snow, life, plasma, clock, clock-led, clock-neon, clock-analog,
                               clock-music, scope, scopering, radial, tunnel, ripples,
                               waterfall, ridges, skyline, burst, lissajous, music, blank
  --screens <m>                Multi-monitor layout for GPU scenes: each (default),
                               span, mirror, perscreen
  --watch <file>               Treat growth of this file as activity, e.g. a log
                               written by a remote-control server
  --fps <n>                    Frame rate (default 30 for GDI scenes, 60 for GPU)
  --gdi                        Use the old GDI renderer even for GPU scenes
  --stats                      Same as --perf-every 5
  --perf-every <seconds>       Perf log sample period while a veil shows (default 10)
  --log-console                Mirror the log to the terminal (or a redirected stdout)
  --debug                      Debug-level logging for this run
  --render-test <dir>          Render the GPU scenes to PNGs in <dir> and quit
                               (with --mode, --screens, --frames <n>)
  --fake-audio                 Drive the music visualizers with synthetic audio
  --audio-device <id|name>     Audio source for this run: default, auto, an endpoint id
                               or part of a device name (e.g. "Out B1")
  --audio-test                 List audio devices with their levels, then log the
                               chosen device's levels for 5 s
  --preview                    Show the animation once, then quit on input
  --settings                   Open the settings window (in the running copy, if any)
  --ignore-display-requests    Show even while a fullscreen app or a keep-display request is in effect
  --count-injected-input       Count input injected by other apps as activity
  --off-monitor <ids>          Screens to turn off, by EDID id (e.g. AUS2740,SAM0DC9),
                               comma-separated for several
  --off-mode <mode>            How they turn off: standby (default, a DDC/CI power-off
                               per screen) or detach (removed from the desktop)
  --off-after <seconds>        How long the animation shows before those screens
                               are turned off (default 300)
  --power-test                 List the screens, whether each answers DDC power
                               control, and the current powercfg /requests entries
  --exit                       Tell a running IdleVeil to quit (with --preview: a running preview)
```

Logs: see [docs/logging.md](docs/logging.md).

## Uninstall

**Settings > Apps > Installed apps > IdleVeil > Uninstall.** This removes the program, its shortcuts and the start-with-Windows entry. Your settings in `%APPDATA%\IdleVeil` are kept; delete that folder too if you want them gone.

Silent install and uninstall (for scripts):

```
IdleVeil-Setup-1.0.0.exe --silent [--no-autostart]
"%LOCALAPPDATA%\Programs\IdleVeil\Uninstall.exe" --uninstall --silent
```

## Files

| Location | Contents |
| --- | --- |
| `%LOCALAPPDATA%\Programs\IdleVeil` | `IdleVeil.exe`, `Uninstall.exe` |
| `%APPDATA%\IdleVeil\IdleVeil.ini` | Your settings |
| `%APPDATA%\IdleVeil\logs\` | App, perf and crash logs, one file per day (kept 7 days; see [docs/logging.md](docs/logging.md)) |

## Building from source

Requirements: Windows 10 or 11. That's it. The build uses the C# compiler that ships with the .NET Framework (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`), so there's no SDK to install.

```powershell
.\build.ps1                 # version 1.0.0
.\build.ps1 -Version 1.1.0  # set the version for a release
```

Output goes to `dist\`:

- `IdleVeil-Setup-<version>.exe`: the installer, with the app embedded
- `IdleVeil-<version>-portable.zip`: the app exe plus this README

Project layout:

```
src\IdleVeil.cs       the app (tray, idle logic, window, Matrix rain and Mystify)
src\Settings\         the settings window (owner-drawn controls, live scene previews)
src\Savers.cs         the other screensaver scenes (GDI), ported from deckviz
src\Gpu\              the Direct3D 11 renderer and its scenes (docs/renderer.md)
src\Audio.cs          WASAPI loopback capture for the music visualizers
src\PerMonitor.cs     runs one copy of the animation per monitor
src\PhysicalInput.cs  real vs injected mouse/keyboard input (Raw Input)
src\Controllers.cs    game controller activity (XInput)
src\DisplayDetach.cs  turning a monitor off and back on, restoring windows
src\Updater.cs        self-update from GitHub releases
installer\Setup.cs    the installer and uninstaller
build.ps1             builds the icon, app, installer and zip
```

The source is limited to C# 5, since that's what the built-in compiler supports.

## How it works

- Idle time comes from Raw Input. Injected input (`SendInput`) arrives without a source device, so it's ignored; real devices always have one. Windows withholds raw input from a normal app while an app running as administrator is in front, so input that `GetLastInputInfo` records but Raw Input never delivered counts as real. With "Ignore input from apps" off, `GetLastInputInfo` is used instead, which sees both. Controllers are polled through XInput.
- Screens are turned off after the animation in one of two ways. **Normal standby** sends the monitor's own DDC/CI power command (VCP 0xD6) to each picked screen, so the desktop layout never changes; if a screen doesn't answer DDC (some KVMs, adapters and monitors don't) it is left alone, and when every screen was picked the whole-display standby broadcast is used instead. **Detach** removes them from the display layout with `SetDisplayConfig`, never saving that layout to Windows' display database; the previous layout and window placements are restored on return. Detach waits until no app has injected input for a minute, so an agent clicking on that monitor isn't disturbed mid-task. If IdleVeil is killed while screens are off, the next start puts them back.
- Before a standby, with **Wait for apps** on, IdleVeil checks whether an app has asked Windows to keep the display on (`powercfg /requests`, which needs admin rights to name them) and waits instead of turning the screen off underneath it.
- The overlay is a topmost, layered, click-through (`WS_EX_TRANSPARENT`), non-activating window.
- Scenes with a GPU version are drawn with Direct3D 11 at native resolution, one flip-model swap chain per monitor shown through DirectComposition, vsynced at 60 fps. If the GPU path can't start, the GDI renderer takes over (the reason is logged). Multi-monitor layout: `screens=` in the ini or the Screens page of the settings window; `scene.<EDID id>=<scene>` picks a scene per monitor in `perscreen` mode. See [docs/renderer.md](docs/renderer.md).
- GPU ambient scenes: plasma, snow, fire, Game of Life, mystify and matrix rain (`src/Gpu/Scenes/`). Span mode composes every scene across all monitors: fire burns along the real bottom edges, snow falls through stacked screens and piles only on floors, matrix columns run from the top edges down through stacked screens, the spectrum is one wide row, centred scenes avoid the empty corners, and clocks sit whole on one screen with a dim ambient layer on the others. Music visualizers: scope, scope ring, radial, tunnel, ripples, waterfall, ridges, skyline, beat burst and Lissajous.
- `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` hides it from screen capture (Windows 10 2004 or later).
- A fullscreen window in front (borderless games included) keeps the veil off; with **Always**, any app that has set `ES_DISPLAY_REQUIRED` does too. Maximized normal windows (ones with a title bar) do not count as fullscreen.
- The cursor is hidden by temporarily swapping the system cursors for blank ones and restoring the user's cursor scheme afterwards (also on start-up, in case of a crash).

## Releasing

Push a tag like `v1.2.0`. The release workflow builds that version and attaches the setup exe, the portable zip, the bare `IdleVeil.exe` and `SHA256SUMS.txt` to a GitHub release. Running copies pick it up within 12 hours.

## License

[MIT](LICENSE)
