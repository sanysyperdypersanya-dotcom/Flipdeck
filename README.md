# FlipDock

An animated panel for Windows 11: docked to the top of the primary monitor, it reserves screen space like the native taskbar (AppBar) and has **two faces**, each with its own pinned apps and widgets. Double-click the empty panel background or press **`Ctrl+Alt+F`** to flip to the other face.

FlipDock is a standalone project (not QuickPalette and unrelated to it). It is a top panel only: the native Windows taskbar stays at the bottom (Start, tray, language switcher live there).

## Running

Portable build: **`dist\FlipDock.exe`** (self-contained single-file executable; .NET 10 is not required).

- The app lives in the system tray; launching `FlipDock.exe` again opens the settings window of the running instance.
- On first launch, FlipDock automatically pins several common apps on both faces so the panel is not empty.

## Panel controls

| Action | How |
|---|---|
| Flip the panel | Double-click the empty panel background (not a button/widget), or press `Ctrl+Alt+F` |
| Launch a pinned app | Click its button |
| Switch to a window / minimize the active one | Click the button of a running app |
| Close a window | **Middle-click** its button, or right-click → "Close window" |
| Force-terminate an app | Right-click a tile → "Terminate app" — closes all processes of the app (for example, Synology Note Station, which otherwise stays in the background) |
| Reorder pinned apps on the panel | Press and drag an icon left/right; the new order is saved immediately and synced with the other panel and settings |
| Pin a running app from the panel | Right-click a tile → "Pin to face N" |
| Add an app/shortcut without opening settings | **Drag and drop** an `.exe`/`.lnk`/`.bat`/`.cmd` from the desktop or Explorer onto the panel — it is pinned to the current face |
| Multiple windows of the same app | Click → window list (the × button closes all windows in the group) |
| New instance of a pinned app | `Shift` + click |
| Unpin / close a window | Right-click the button |
| Settings, hide, exit | Right-click the panel background or use the tray menu |
| Toggle top-panel auto-hide | Right-click the panel background → auto-hide toggle; tray → auto-hide; Settings → Panel |

## Compact panel styles

The top panel style is selected in **Settings → Panel → "Top panel style"** (defaults to **Capsule**). The panel no longer draws a full-width strip: only the content area is visible, while the rest of the panel height stays transparent (work-area reservation is unchanged).

- **Capsule (A)** — app icons and widgets sit together inside one compact rounded capsule centered on screen. Long app lists scroll horizontally and stay within the screen bounds.
- **Individual tiles (C)** — every app icon gets its own rounded tile with no shared background; widgets stay in a separate block on the right, as before.
- Both styles follow the active theme (dark/light/system).

## Top-panel auto-hide

Enable it in **Settings → Panel → "Auto-hide top panel"**, from the tray, or from the panel context menu (off by default).

- The panel no longer reserves screen space (the work area is full; maximized windows do not shrink) and hides itself.
- To reveal the panel, move the cursor to the **top edge of the screen** (first 2 px). It appears as a topmost overlay without changing the work area, like the native Windows auto-hide taskbar.
- When the cursor leaves the panel (below its height), it retracts after about 0.45 s. While a FlipDock context menu, calendar, or another popup is open, the panel does not hide.
- `Ctrl+Alt+F` or tray → "Show/Flip" reveals the hidden panel and keeps it visible until the cursor visits it; subsequent presses flip faces. Dragging files onto the top edge also reveals the panel for pinning.
- Full-screen apps hide the panel as before. In auto-hide mode the panel **never appears on top-edge hover** while a full-screen app is active, even if "Hide panel when an app is full screen" is disabled. The same applies to a regular window (for example, a browser) maximized with the maximize button. After restoring or closing that window, the panel works normally again.
- While the desktop itself is in the foreground (no application window is active, e.g. right after a full-screen app is closed), the auto-hide panel appears automatically and stays visible. It retracts again as soon as you switch to an application window; an explicit "Hide panel" from the tray/context menu is still respected.

| Action | How |
|---|---|
| Open the monthly calendar | Click the clock |
| Show a hidden panel | `Ctrl+Alt+F` or tray → "Show panel" |

The panel does not steal focus from the active app (like the native taskbar). When a full-screen app is open or a window is maximized, FlipDock releases reserved space and hides (with the hide setting on); after the window is restored, minimized, or closed the panel returns. If `explorer.exe` restarts, the AppBar registration is restored automatically. If Windows refuses AppBar registration, the panel works as a regular topmost window and shows a warning.

## Widgets: System and PC Fans

- **System** (two rows on the panel):
  - `CPU 6% —°   GPU 4% 32°` — CPU and GPU load and temperature;
  - `FPS 60 · Ping 7 ms` — FPS and ping to `1.1.1.1` (ICMP, about every 4 s; `—` if there is no reply).
  - Hover tooltip: CPU, GPU name and state, RAM, battery, FPS source, ping target and time, administrator-rights hint.
  - **FPS**: when RTSS / MSI Afterburner is running and tracking the active game, the real game FPS is shown (read from `RTSSSharedMemoryV2` shared memory); otherwise the current primary display refresh rate is shown, explicitly noted in the tooltip.
- **PC Fans** (add via Settings → Faces & apps → "+ Fans"; included on face 1 in new settings): fan speeds in RPM. GPU fans come first (`GPU1`, `GPU2`), followed by motherboard/CPU/case fans when sensors are available. The full list (board, sensor, RPM) is in the tooltip.
- **Sensors**: `LibreHardwareMonitorLib 0.9.6` (MPL-2.0) is the only third-party library. GPU temperature and fans work without special privileges (NVAPI/ADL). **CPU temperature and motherboard fan speeds** require administrator rights: tray → "Restart as administrator…" → confirm UAC; the current instance saves settings and exits, and the new one starts elevated (`--takeover` handshake verified). Without those rights, `—` / "no data" is shown and the tooltip explains why. Autostart from the tray launches the regular (non-admin) instance.

## Settings (tray → "Settings…" or relaunching FlipDock)

- **Additional panel** — height 36–96 DIP (default 52), top-panel style (Capsule / Individual tiles), icon drag animation, macOS-style app launch animation (both can be turned off), hide in full screen or when a window is maximized, top-panel auto-hide, hotkey capture (if the combination is taken, the previous hotkey remains active), theme: System / Dark / Light.
- **Faces & apps** — face title; pinned apps (add from the Start Menu/Store catalog, "Browse…" for `.exe`/`.lnk`, remove, reorder); widgets (**clock & calendar**, **system**: CPU/GPU, temperatures, FPS, ping; **PC fans**: RPM) — add, remove, reorder. Changes apply with "Save"; "Close" without saving discards them.
- **General** — **interface language: Українська / English** (applies to the whole UI: settings, panel menus, tray, widget labels and tooltips), autostart (`HKCU\...\Run`), settings and log file paths.

## Data

- `%APPDATA%\FlipDock\settings.json` — settings (atomic writes; a corrupt file is moved to `*.corrupt` and defaults are applied with a warning);
- `%LOCALAPPDATA%\FlipDock\logs\app.log` — application log (rotates after about 1 MB).

## Build and tests

Requires .NET 10 SDK and Windows 11 x64.

```powershell
dotnet test FlipDock.slnx --nologo -v q
dotnet run --project src\FlipDock.App\FlipDock.App.csproj
.\tools\publish.ps1     # self-contained single-file exe in dist\
.\tools\make-icon.ps1   # regenerate Assets\FlipDock.ico/.png
```

Project structure:

- `src\FlipDock.Core` — settings models and normalization (including interface language), settings store, localization, hotkeys, launch command builder, window grouping and face button composition, widget types, calendar grid;
- `src\FlipDock.App` — WPF top panel window (AppBar, flip animation, context menus), `FaceView`, widgets (clock + calendar, system sensors, PC fans), services (app catalog, icons, window tracker, window activation, fullscreen detection, hotkey, tray, themes, autostart, `HardwareMonitorService` based on LibreHardwareMonitor, `FpsProvider` — RTSS or display refresh rate), localization markup extension, settings window;
- `tests\FlipDock.Tests` — xUnit tests: 74 tests (settings, localization Ukrainian/English, panel styles, search/launch, button composition, calendar, pinning from the panel and drag-and-drop, reordering tiles on the panel, running-app badges, splitting open windows between panels, fullscreen/maximized suppression, desktop auto-hide reveal, process termination).

## Manually verified

- The panel docks at the top (work area reduced by 52 px); maximized windows do not go underneath it; the native taskbar at the bottom works.
- Flipping with the `Ctrl+Alt+F` hotkey and by double-clicking the background; the active face is saved in `settings.json`.
- Running windows appear as buttons: click minimizes the active window, clicking again restores and activates it; right-click opens Pin / Close / Terminate actions.
- Full-screen and maximized windows suppress the top panel (with "Hide panel when an app is full screen or a window is maximized" on) until the window is restored, minimized, or closed; back on the desktop the auto-hide panel reveals itself automatically and stays visible.
- Auto-hide reveals the panel on top-edge hover and retracts it after about 0.45 s when the cursor leaves (while an application window is active).
- Dragging pinned tiles reorders them and saves the new order immediately; 50 pinned apps stay within the screen and scroll horizontally.
- Compact Capsule and Individual tiles styles verified in dark and light themes; settings window text is white.
- Dragging files onto the panel pins them; the "Terminate app" action fully closes classic apps (tested with Notepad and Synology Note Station).
- English interface verified live: settings window has no Ukrainian UI strings, "Additional panel" tab appears, top-panel context menu is English, and widget counters show `CPU` / `GPU`; Ukrainian remains the default.
- Animations: while dragging a pinned icon, an enlarged tile follows the cursor horizontally and neighboring icons shift live (order is restored if the drag is cancelled and saved on drop); clicking an app makes its icon bounce like macOS. Both animations can be disabled in Settings → Additional panel.
