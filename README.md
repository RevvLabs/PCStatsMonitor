<p align="center">
  <a href="https://revvlabs.github.io/PCStatsMonitor/"><img src="docs/banner.svg" alt="PC Stats Monitor: see what your hardware is doing, on the desktop and in the game" width="100%"></a>
</p>

<p align="center">
  <a href="https://github.com/RevvLabs/PCStatsMonitor/releases/latest"><img src="docs/download.svg" alt="Download for Windows" height="52"></a>
</p>

<p align="center">
  Windows 10/11 x64 · Free and open source (MIT)<br>
  <a href="https://revvlabs.github.io/PCStatsMonitor/">Website and live demo</a> ·
  <a href="#install">Install</a> ·
  <a href="#build-from-source">Build from source</a>
</p>

PC Stats Monitor puts your CPU, GPU, memory and storage on four live gauges, and your FPS on a
small overlay that sits on top of your game. It can also set your monitors' brightness and contrast.
It lives in the system tray and stays out of the way.

## Dashboard

<p align="center">
  <img src="docs/dashboard.svg" alt="Animated dashboard: CPU, GPU, memory and storage gauges reacting as a game starts" width="100%">
</p>

- Load, temperature, clock speed, power draw and fan speed, wherever your hardware exposes them
- Several drives? Flip through them on the storage panel, with each drive's partitions tagged
- Temperatures in °C or °F
- Fast metrics refresh every second and slow ones less often. Polling pauses while the window is hidden
- **Potato mode** turns off the rings and animations for minimal resource usage

## In-game overlay

<p align="center">
  <img src="docs/overlay.svg" alt="Animated overlay pill showing FPS, CPU, GPU and RAM on top of a driving game" width="100%">
</p>

- Live FPS of the game you're playing, in borderless and exclusive fullscreen, with
  DirectX 9/10/11/12, Vulkan and OpenGL
- CPU and GPU load and temperature, RAM and disk, each of which you can switch off
- Click-through, always on top, never steals focus, hidden from Alt-Tab
- Change the position, monitor, size, font, opacity, background and corners, and see it update live
- <kbd>Alt</kbd> + <kbd>M</kbd> shows or hides it from inside a game (you can change the keys)

## Brightness and contrast

- Change each monitor's real backlight and contrast from Settings → Brightness, the same as its
  on-screen menu buttons, using DDC/CI. Laptop screens get brightness through Windows
- **Link all** moves every monitor together, and **Day** / **Night** presets set them in one click
- Values are read from the monitors themselves, so nothing fights Night Light or colour profiles
- A monitor that doesn't answer over DDC/CI (switched off in its menu, or behind some docks and
  KVM switches) is shown as not adjustable

## Keyboard shortcuts

These work from anywhere, even while a game has focus. Change any of them, or turn it off,
in Settings → Shortcuts.

| Action | Default |
|---|---|
| Open the dashboard | <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>P</kbd> |
| Open settings | <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>S</kbd> |
| Show or hide the overlay | <kbd>Alt</kbd> + <kbd>M</kbd> |

### How the FPS counter works

<p align="center">
  <img src="docs/fps-flow.svg" alt="Your game presents a frame, Windows logs it as an ETW event, PC Stats Monitor counts one second of events, the overlay shows the result" width="100%">
</p>

Nothing is injected into your game. Windows already traces every frame a game presents, and the app
counts those events, which is the technique behind [PresentMon](https://github.com/GameTechDev/PresentMon).

<details>
<summary>The technical version</summary>

<br>

A real-time ETW session subscribes to the `Microsoft-Windows-DXGI`, `Microsoft-Windows-D3D9`
and `Microsoft-Windows-DxgKrnl` providers and counts frame-present events
(`Present::Start`, and kernel `Present/Flip/Blit` for APIs that bypass DXGI) for the process
that owns the foreground window. Counts are windowed over one second using event-header
timestamps. Kernel-only sources below 20 fps are treated as desktop-app noise and ignored.
See [`FpsMonitor.cs`](src/PCStatsMonitor.Providers.Windows/FpsMonitor.cs).

</details>

## Real screenshots

The graphics above are animated illustrations with sample numbers. This is the app itself:

| Dashboard | Overlay |
|---|---|
| ![Dashboard with live circular gauges for CPU, GPU, memory and storage](docs/dashboard.png) | ![Overlay pill showing FPS 60, CPU, GPU and RAM over a game](docs/overlay.png) |

## Install

1. Download `PCStatsMonitor-Setup-<version>.exe` from the [latest release](https://github.com/RevvLabs/PCStatsMonitor/releases/latest).
2. Run it and approve the administrator prompt.
3. Open PC Stats Monitor. Later launches skip the prompt, and the app keeps itself up to date.

Closing the window can send the app to the system tray, and **Start with Windows** is in Settings.

<details>
<summary>Why it needs administrator rights and the PawnIO driver</summary>

<br>

- **Administrator** — ring0 sensor access (LibreHardwareMonitor), NVML and the real-time
  ETW session for FPS capture all require elevation. The app manifest requests it once;
  installed launches go through a scheduled task so there is no UAC prompt after install.
- **[PawnIO](https://pawnio.eu/)** driver for CPU temperature/clock/power sensors.
  Microsoft revoked WinRing0's signing certificate in 2024, so LibreHardwareMonitor can no
  longer load its own driver — PawnIO is the signed, HVCI-compatible replacement.
  The installer bundles and installs it silently.

</details>

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
git clone https://github.com/RevvLabs/PCStatsMonitor.git
cd PCStatsMonitor
dotnet build PCStatsMonitor.sln
```

Or run `build_and_run.bat` (Windows) / `build_and_run.sh` (Linux).

> **Note:** `dotnet run` bypasses the app manifest (the host is dotnet.exe), so sensors read
> N/A without elevation. For a real test, build and launch the produced exe.

To produce the installer (requires [Inno Setup 6](https://jrsoftware.org/isinfo.php)):

```powershell
dotnet publish src/PCStatsMonitor.App/PCStatsMonitor.App.csproj -c Release -f net10.0-windows -r win-x64 -o publish/win-x64
iscc installer/PCStatsMonitor.iss
# → dist/PCStatsMonitor-Setup-<version>.exe
```

Releases are built by GitHub Actions on every code push to `main`
(see [`release.yml`](.github/workflows/release.yml)).

## Project layout

| Path | What it is |
|---|---|
| `src/PCStatsMonitor.App` | Avalonia UI: dashboard, overlay window, tray, settings |
| `src/PCStatsMonitor.Core` | Sensor pump, metric model, polling cadence, provider interface |
| `src/PCStatsMonitor.Providers.Windows` | Windows providers: PDH, WMI, EMI, NVMe, memory, FPS (ETW) |
| `src/PCStatsMonitor.Providers.Lhm` | LibreHardwareMonitor provider (CPU/GPU/fan sensors) |
| `src/PCStatsMonitor.Providers.Linux` | Linux providers (hwmon subset) |
| `tests/` | Unit tests for Core and the LHM provider |
| `scripts/` | Generators for the tray icon and the animated README graphics |
| `installer/` | Inno Setup script + bundled PawnIO redistributable |
| `LhmDump/` | Dev utility: dumps every sensor LibreHardwareMonitor sees on this machine |

The project website (plain HTML, CSS and JavaScript, no build step) lives on the
[`website`](https://github.com/RevvLabs/PCStatsMonitor/tree/website) branch.

## Credits

- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0) — hardware sensor backend
- [PawnIO](https://pawnio.eu/) — signed kernel driver for MSR/SuperIO access
- [Intel PresentMon](https://github.com/GameTechDev/PresentMon) — the ETW frame-present technique the FPS capture is based on
- [Microsoft.Diagnostics.Tracing.TraceEvent](https://github.com/microsoft/perfview) — managed ETW consumption
- [Avalonia UI](https://avaloniaui.net/) — cross-platform .NET UI framework

## License

[MIT](LICENSE)
