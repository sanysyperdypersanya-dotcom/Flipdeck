# FlipDock

An animated panel for Windows 11: docked to the top of the primary monitor, it reserves screen space like the native taskbar (AppBar) and has **two faces**, each with its own pinned apps and widgets. Double-click the empty panel background or press **`Ctrl+Alt+F`** to flip to the other face.

FlipDock is a standalone project (not QuickPalette and unrelated to it). By default, the native taskbar stays at the bottom (Start, tray, language switcher live there), and FlipDock works as an additional top panel. **Double-click the native taskbar** to enable replacement mode: the native taskbar auto-hides and FlipDock docks at the bottom while the top panel remains.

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

Each panel has its own style: **Settings → Panel → "Top panel style" / "Bottom dock style"** (both default to **Capsule**). The panel no longer draws a full-width strip: only the content area is visible, while the rest of the panel height stays transparent (work-area reservation is unchanged).

- **Capsule (A)** — app icons and widgets sit together inside one compact rounded capsule centered on screen. Long app lists scroll horizontally and stay within the screen bounds.
- **Individual tiles (C)** — every app icon gets its own rounded tile with no shared background; widgets stay in a separate block on the right, as before.
- Both styles follow the active theme (dark/light/system) and can be combined independently — for example, Capsule on top and Individual tiles on the bottom.

## Splitting open apps between panels

Setting: **Settings → Panel → "Separate open apps between panels"** (off by default). It applies only in taskbar-replacement mode when both FlipDock bars are visible — the top panel and the bottom dock.

- The top panel shows its pinned apps (from the shared pinned list) and **does not show windows** launched from elsewhere.
- An app launched from a pinned tile on the **top panel** gets its running indicator only on the top panel (its tile is not highlighted on the bottom dock and its window is not added there).
- Everything else — launched from the **bottom dock**, desktop, Start menu, or anywhere outside FlipDock — is shown only on the bottom dock, like a regular taskbar.
- Closing a window/restarting resets the association: if the app is later opened outside the panel, it is treated as a bottom-dock app.
- If the setting is disabled or taskbar-replacement mode is exited, both panels show all open windows again.
- Pinning/unpinning and dragging from either panel update both panels immediately; face flipping is synchronized.

## Top-panel auto-hide

Enable it in **Settings → Panel → "Auto-hide top panel"**, from the tray, or from the panel context menu (off by default).

- The panel no longer reserves screen space (the work area is full; maximized windows do not shrink) and hides itself.
- To reveal the panel, move the cursor to the **top edge of the screen** (first 2 px). It appears as a topmost overlay without changing the work area, like the native Windows auto-hide taskbar.
- When the cursor leaves the panel (below its height), it retracts after about 0.45 s. While a FlipDock context menu, calendar, or another popup is open, the panel does not hide.
- `Ctrl+Alt+F` or tray → "Show/Flip" reveals the hidden panel and keeps it visible until the cursor visits it; subsequent presses flip faces. Dragging files onto the top edge also reveals the panel for pinning.
- Full-screen apps hide the panel as before. In auto-hide mode the panel **never appears on top-edge hover** while a full-screen app is active, even if "Hide panel when an app is full screen" is disabled. The same applies to a regular window (for example, a browser) maximized with the maximize button. After restoring or closing that window, the panel works normally again. Auto-hide does not affect the bottom dock in taskbar-replacement mode — it stays visible.

| Action | How |
|---|---|
| Open the monthly calendar | Click the clock |
| Show a hidden panel | `Ctrl+Alt+F` or tray → "Show panel" |

The panel does not steal focus from the active app (like the native taskbar). When a full-screen app is open, FlipDock releases reserved space and hides; after leaving full-screen mode it returns. If `explorer.exe` restarts, the AppBar registration is restored automatically. If Windows refuses AppBar registration, the panel works as a regular topmost window and shows a warning.

## Replacing the native Windows taskbar

By default, FlipDock is an additional top panel. To replace the native bottom taskbar:

- **Double-click the native taskbar** (empty area or buttons; double-clicks on the tray/clock are ignored so tray apps remain accessible);
- or tray → "Replace taskbar with FlipDock";
- or right-click the FlipDock background → "Replace taskbar with FlipDock" / "Restore native taskbar";
- or **Settings → Panel → "Replace Windows bottom taskbar"**.

What happens:

- The native taskbar is switched to auto-hide (its original state is remembered; if it was already auto-hidden, it is left unchanged).
- The FlipDock bottom dock appears with the same two faces (apps + widgets); the top panel remains. Flipping (double-click either panel background or `Ctrl+Alt+F`) flips both panels synchronously.
- A 4 px strip is left below the dock: hovering the **bottom edge of the screen** raises the native taskbar above the dock (Start, search, tray). You can use it normally, and **double-clicking it** restores the normal mode.
- On exiting FlipDock, the native taskbar is restored automatically; replacement mode itself is saved and resumed on the next launch.

## Widgets: System and PC Fans

- **System** (two rows on the panel):
  - `CPU 6% —°   GPU 4% 32°` — CPU and GPU load and temperature;
  - `FPS 60 · Ping 7 ms` — FPS and ping to `1.1.1.1` (ICMP, about every 4 s; `—` if there is no reply).
  - Hover tooltip: CPU, GPU name and state, RAM, battery, FPS source, ping target and time, administrator-rights hint.
  - **FPS**: when RTSS / MSI Afterburner is running and tracking the active game, the real game FPS is shown (read from `RTSSSharedMemoryV2` shared memory); otherwise the current primary display refresh rate is shown, explicitly noted in the tooltip.
- **PC Fans** (add via Settings → Faces & apps → "+ Fans"; included on face 1 in new settings): fan speeds in RPM. GPU fans come first (`GPU1`, `GPU2`), followed by motherboard/CPU/case fans when sensors are available. The full list (board, sensor, RPM) is in the tooltip.
- **Sensors**: `LibreHardwareMonitorLib 0.9.6` (MPL-2.0) is the only third-party library. GPU temperature and fans work without special privileges (NVAPI/ADL). **CPU temperature and motherboard fan speeds** require administrator rights: tray → "Restart as administrator…" → confirm UAC; the current instance saves settings and exits, and the new one starts elevated (`--takeover` handshake verified). Without those rights, `—` / "no data" is shown and the tooltip explains why. Autostart from the tray launches the regular (non-admin) instance.

## Settings (tray → "Settings…" or relaunching FlipDock)

- **Panel** — height 36–96 DIP (default 52), top-panel and bottom-dock styles (Capsule / Individual tiles), hide in full screen, replace the native bottom taskbar, top-panel auto-hide, hotkey capture (if the combination is taken, the previous hotkey remains active), theme: System / Dark / Light.
- **Faces & apps** — face title; pinned apps (add from the Start Menu/Store catalog, "Browse…" for `.exe`/`.lnk`, remove, reorder); widgets (**clock & calendar**, **system**: CPU/GPU, temperatures, FPS, ping; **PC fans**: RPM) — add, remove, reorder. Changes apply with "Save"; "Close" without saving discards them.
- **General** — autostart (`HKCU\...\Run`), settings and log file paths.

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

- `src\FlipDock.Core` — settings models and normalization, settings store, hotkeys, launch command builder, window grouping and face button composition, widget types, calendar grid;
- `src\FlipDock.App` — WPF panel window (AppBar, flip animation, context menus), `FaceView`, widgets (clock + calendar, system sensors, PC fans), services (app catalog, icons, window tracker, window activation, fullscreen detection, hotkey, tray, themes, autostart, `NativeTaskbar` for native taskbar auto-hide, `TaskbarWatcher` for double-clicking it, `HardwareMonitorService` based on LibreHardwareMonitor, `FpsProvider` — RTSS or display refresh rate), settings window;
- `tests\FlipDock.Tests` — xUnit tests: 57 tests (settings, panel styles, search/launch, button composition, calendar, pinning from the panel and drag-and-drop, reordering tiles on the panel, running-app badges, splitting open windows between panels, fullscreen suppression, process termination).

## Manually verified

- The panel docks at the top (work area reduced by 52 px); maximized windows do not go underneath it; the native taskbar at the bottom works.
- Flipping with the `Ctrl+Alt+F` hotkey and by double-clicking the background; the active face is saved in `settings.json`.
- Different app and widget sets on both faces; app icons, clock and system counters update.
- Running windows appear as buttons: click minimizes the active window, clicking again restores and activates it.
- Full-screen window: the panel hides and releases its space (top work area 0) and returns after closing (52 px).
- The settings window opens on relaunching FlipDock; saving applies the theme/settings and re-registers the panel; Dark and Light themes verified.
- A second instance does not start; it opens the settings of the first one.
- Taskbar-replacement mode: double-clicking the native taskbar makes it auto-hide and adds the FlipDock bottom dock (work area 52 px at top + 56 px at bottom); hovering the bottom edge raises the native taskbar above the dock; double-clicking it restores the native taskbar (work area back to 52 px at top) and closes the bottom dock; double-clicking the bottom dock background flips both panels.
- Panel buttons: small hover pin/close badges were removed; actions are available in the right-click menu (pin, close, terminate); middle-clicking a tile closes the window (verified with Calculator).
- Dragging files onto the panel pins `.exe`/`.lnk` on the active face and shows the "Drop to pin…" hint; unsupported files are reported with a toast (covered by `PanelViewModelTests` / `FaceEditingTests`).
- Sensors (without admin rights, Ryzen 7 5800X + RTX 4070): the system widget showed `CPU 6% —°   GPU 4% 32°` and `FPS 60 · Ping 7 ms`; the PC Fans widget showed `GPU1 1474 · GPU2 1483`; CPU temperature and motherboard fans are shown as `—` / "no data" without admin rights. The `--takeover` relaunch handshake (exit old instance, start new one) is verified.
- Auto-hide: enabling it from the context menu removes the reservation (top work area 0), hovering the top edge shows the panel, moving the cursor away retracts it after about 0.45 s; disabling it restores the panel.
- Splitting open apps (taskbar-replacement mode + setting enabled): the top panel showed only 6 pinned tiles with no open windows; the bottom dock showed 6 pinned apps + running OpenCode/Requests/Brave. Calculator launched from the top panel had its close button only on top (closed with it) and no indicator on the bottom; external `charmap.exe` appeared only on the bottom; Notepad++ launched from the bottom dock had its close button only on the bottom. Pinning an app from the bottom dock immediately added its tile to the top panel.
- Compact styles: mixed "top — Capsule / bottom — Individual tiles" and vice versa verified in dark and light themes; the capsule wraps only the content and is centered, tiles have their own rounded background. Right-clicking the transparent part of the panel opens the FlipDock menu; closing a running app works via right-click → "Close window"; a list of 50 pinned apps stays within the screen and scrolls. Both style selectors in Settings show the saved values.
- Full-screen app + auto-hide: with "Hide panel when an app is full screen" disabled, hovering the top edge did not show the panel while a full-screen window was open; after closing it, the panel appeared on hover again.
- Maximized window (maximize button, e.g. a browser) + auto-hide: hovering the top edge did not show the top panel while the window was maximized; after restoring the window, the panel appeared again.
- Dragging tiles on the panel: dragged the first pinned icon to the end — the order changed immediately and was saved in `settings.json`; clicking the icon did not launch it.
- App context menu: a running Synology Note Station showed "Pin…", "Close window", "Terminate app"; "Terminate app" on a test Notepad closed the process completely.

## Known limitations and roadmap

- The panel only supports the top/bottom edge of the primary monitor; other edges/monitors are planned for future versions.
- Auto-hide applies to the top panel; the bottom dock in taskbar-replacement mode stays visible (the native taskbar beneath it is auto-hidden).
- Start, the system tray and language switching remain in the native taskbar; in replacement mode it is auto-hidden and available by hovering the bottom edge of the screen (or via `Win` if Windows opens Start).
- If FlipDock is force-terminated in replacement mode, the native taskbar stays auto-hidden until FlipDock starts again (the mode resumes) or auto-hide is disabled in Windows settings. Normal exit from the tray/menu restores the native taskbar immediately.
- Double-clicking the native taskbar in the tray/clock area does not toggle replacement mode (to avoid interfering with tray apps).
- The multi-window list is text-only, without DWM thumbnails.
- Widgets: clock+calendar, system (CPU/GPU, temperatures, FPS, ping), PC fans. Weather, media (GSMTC), and notes are planned.
- CPU temperature and motherboard fan speeds are unavailable without administrator rights (sensor driver limitation); game FPS is shown only with RTSS/Afterburner running, otherwise the display refresh rate is shown.
- UWP apps are grouped by AUMID; classic apps by executable path.
