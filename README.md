# GlassDock

[![License: MIT](https://img.shields.io/github/license/leemadov/GlassDock)](LICENSE)
![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6)

A free, open-source macOS-style desktop for Windows 10/11, inspired by MyDockFinder. It's a single executable: no installer, no runtime to download and no SDK needed to build it.

![GlassDock demo: dock magnification, Launchpad, Spotlight, Finder, About This PC, System Settings, Control Center, the Dynamic Island, Notification Center and the Sound menu](docs/demo.gif)

Run `GlassDock.exe` and the dock and menu bar appear. Quit from the logo menu in the top-left corner. You can get the ready-built exe from this repository's Releases tab, or build it yourself with `build.bat` (see Build and run below).

## Why GlassDock?

- **Free and open source** (MIT). There's no paid version and nothing is locked.
- **Small and self-contained.** The animation loop runs while something is moving, status badges use a lightweight timer, and download activity is checked in the background. A watchdog restarts the app if it hangs.
- **The whole macOS look, not just a dock:** a menu bar, Launchpad, Spotlight, Finder and Stacks.
- **Nothing to install.** It runs on the .NET Framework that ships with Windows, and building it only needs `build.bat`.
- **Hackable.** Plain C#, with one file per feature. See [How it's built](#how-its-built).

## Workspace feature preview

Desktop Scenes, the Shelf, local desktop commands, independent monitor pins, living status badges, Finder tabs/split view, Dock Studio previews/custom icons, and verified update/rollback controls are available in v0.3.0-preview.1. Open **Desktop Scenes & Dock Studio** from the logo menu or dock context menu. See [Workspace guide](docs/WORKSPACE.md) for controls and limits.

## Features

**Dock**
- Magnification that follows the cursor smoothly, with the dock widening around it
- Bouncing launch animation, running-app dots and hover name bubbles
- Drag icons to reorder them. Drag one off the dock to remove it (it disappears with a poof)
- Drop files onto an app to open them with it, onto the Trash to delete them, or onto empty space to pin them
- **Drag between windows**: hold anything you are dragging (files, text, links) over a running app's icon and its window comes to the front, so you can drop into it. This is macOS spring-loading, and it stands in for the Windows taskbar's drag-hover
- Open apps that aren't pinned show up automatically (Store apps included)
- GlassDock's own Settings and About This PC windows appear on every dock with dedicated gear/computer icons. Click to minimize or restore; right-click to select, hide or close their windows. Finder keeps its existing icon, and transient popups/dialogs stay out of the dock
- Right-click an icon to see its open windows plus Keep in Dock, Show in Finder, Hide and Quit
- Downloads stack: a grid of your recent downloads with thumbnails
- Trash shows when it's empty or full and can be emptied from the dock
- **Live frosted glass** by default: the original blur samples the windows behind the dock, Finder, Settings and menus. Sampling windows can disappear from screenshots and recordings. Turn **Live glass** off in Desktop & Dock to use a blurred wallpaper backdrop that remains visible in capture
- **Bottom, left or right** placement, with upright icons, inward magnification and bouncing, edge auto-hide, drag to reorder/remove, menus, previews and Downloads. Crowded docks shrink to fit the screen, including magnification
- **A Dock on every display** by default, with shared pinned apps and running-app indicators. Desktop & Dock can switch back to a single selected display; the menu bar uses the selected display. Previews, Downloads, Launchpad, Spotlight and new Finder windows follow the dock you use. Display changes add/remove docks and release their reserved space
- Auto-hide with a slide animation
- Fullscreen hiding follows each monitor's front window, so fullscreen video stays unobstructed while another monitor has keyboard focus

**Menu bar**
- The bold name of the active app, plus File / Edit / View / Window / Help menus that send the matching shortcuts to that app
- Logo menu: About This PC, System Settings, Force Quit, Sleep, Restart, Shut Down, Lock Screen and Log Out
- Status icons for sound, battery, network, Spotlight and Control Center, plus the clock
- **Background Apps** (`^`): the apps that normally sit in the Windows system tray (Steam, WhatsApp, Discord and so on), with their tray icons. Clicking an app brings back its window: GlassDock first un-hides the app's hidden main window, then falls back to the app's Start-menu entry. Right-click an app to quit or force-quit it. **Windows Tray Icons…** opens the real Windows tray flyout, so you can use each app's own tray menu. Windows records every tray icon under `HKCU\Control Panel\NotifyIconSettings`, and GlassDock lists the ones whose process is running.
- Text switches between white and black based on how bright your wallpaper is

**Traffic lights on every app**: red/yellow/green dots cover each app's − □ × buttons and close, minimize or zoom the window. They turn gray when the window isn't active and show ×, − and + on hover. GlassDock asks each app where its buttons are (the same hit-test Windows uses for clicks, or UI Automation for apps like File Explorer), so it also works for apps that draw their own title bars. The dots are a small overlay that follows the window rather than a change inside the app, so they can trail a frame behind while you drag a window, and apps that don't report their buttons are left alone. You can turn this off in Settings.

**No separate title bar**: as on a Mac, the lights sit at the top left, right on the window. Windows' own title bar is covered with the colors of what's right under it, with the window's name in the middle; you can still drag it, double-click it or right-click it as before. Nothing inside the app is changed. Apps that draw their own top (Chrome, File Explorer, Office) keep it: their lights go to the left only if that corner is empty, and stay on the right where they have tabs or menus there. **Lights on the left, no separate title bar** in Settings > Desktop & Dock turns it off.

**Launchpad**: every installed app (Win32 and Store) in pages. The desktop blurs and the icons zoom in when it opens. Swipe, scroll or use the arrow keys to change pages, and type to search. Start-menu clutter (web links, folder shortcuts, uninstallers, admin consoles, developer shells, WSL's Linux GUI apps) is filtered out. Right-click any app to choose **Hide from Launchpad**, and use **Show All** in Settings to bring hidden apps back. Spotlight still finds hidden apps.

**Spotlight** (`Alt+Space`): search apps, files (through the Windows Search index) and math (`12*7+3`), or fall back to a web search. `Ctrl+Enter` shows the selected result in Finder.

**Finder**: a file browser with an editable folder path bar (Ctrl+L, Enter to navigate, Escape to cancel), traffic-light buttons, a sidebar (Applications, Desktop, Documents, Downloads, drives and so on), image and video thumbnails, back/forward, a filter box, drag and drop (including onto sidebar folders and Trash), copy/paste, Move to Trash, Get Info and New Folder. Toggle icons/list with the toolbar button or `Ctrl+1` / `Ctrl+2`; list view shows name, size, kind and modification date. Rename a selected file or folder with `F2` or **Rename…** in its context menu. Renaming validates Windows filenames and never overwrites an existing destination. Finder and Settings stay open when you switch to another app, including on another monitor; minimize them explicitly when wanted.

**System Settings**: a macOS-style window with a sidebar and a real page for each category, so nothing sends you to the Windows Settings app. It covers Wi-Fi, Bluetooth, Network, Notifications, Sound, Displays, Wallpaper, Battery, Lock Screen, Privacy, Users, Keyboard, Mouse and Printers, plus GlassDock's own pages: Desktop & Dock (icon size, magnification, spacing between apps, auto-hide, animations, indicators), Appearance (Light, Dark or follow Windows) and Control Center (menu bar height). **Displays** also has **color profiles** (Standard, Vivid, OLED, Studio, Cinema, Night, Grayscale, or your own mix) that tint everything on screen while GlassDock runs. The **Wallpaper** page keeps a library: photos you add stay until you remove them. **About This PC** (logo menu) copies macOS's About This Mac.

## Build and run

```bat
build.bat
bin\GlassDock.exe
```

`build.bat` uses the C# compiler that ships with Windows (.NET Framework 4.8), so there's nothing to install. `build.bat check` runs the self-checks in `tests/`. `build.bat check --ui` additionally runs opt-in desktop integration checks and writes UI snapshots to `bin/qa/`; `build.bat check --preview` keeps the isolated test windows open for inspection. See [Testing](docs/TESTING.md) for coverage and hardware checks.

**x64 and ARM64.** `GlassDock.exe` is one "any CPU" build. On Windows on ARM with .NET Framework 4.8.1 (included in Windows 11 22H2 and later) it runs natively as an ARM64 program. With only 4.8 installed, Windows runs it through x64 emulation instead. **Settings › General › About › Architecture** shows which one you're getting.

To build the optional C++ Liquid Glass renderer, install Visual Studio C++ Build Tools and a Windows SDK, then run `build.bat native x64` or `build.bat native arm64` from an x64 build host. The ARM64 target also requires the ARM64 C++ tools. Keep `GlassDock.LiquidGlass.dll` next to the executable and match the DLL to the app's process architecture. GlassDock falls back to its C# renderer when the DLL is unavailable. Run `build.bat check --glass-native` for a byte-for-byte comparison of the two renderers.

- Quit from the menu bar logo menu with **Quit GlassDock**, or run `GlassDock.exe --quit`.
- Settings live in `%APPDATA%\GlassDock\settings.txt` and errors are written to `error.log` in the same folder.

## The Windows taskbar

Explorer always creates the taskbar, so GlassDock keeps it out of sight instead. When **Hide the Windows taskbar** is on, GlassDock switches the taskbar to auto-hide and hides it completely. Auto-hide stays on after you quit, so together with **Open GlassDock at login** the taskbar never appears at sign-in. While GlassDock isn't running, you can still reach the taskbar at the bottom edge of the screen. Turning the setting off restores your original taskbar.

GlassDock reloads itself if it freezes. A watchdog thread pings the UI every 2 seconds, and if about 12 seconds pass with no answer it starts a fresh copy. It also restarts if the graphics driver resets (which can happen when a game starts), because WPF stops drawing when that happens.

## How it's built

Plain WPF written in code, one file per feature, in `src/`:

| File | What |
|---|---|
| `Dock.cs` | dock, drag ghost and poof, Downloads stack |
| `Preview.cs` | live window previews beside a dock icon |
| `DisplayLayout.cs` | selected display, coordinate conversion, edge placement and popup bounds |
| `MenuBar.cs` | menu bar |
| `Launchpad.cs`, `Spotlight.cs` | full-screen app grid, search panel |
| `Finder.cs` | Finder window, the shared mac window chrome, the System Settings window |
| `Panes.cs`, `SystemInfo.cs` | the System Settings pages and About This PC; the Windows APIs behind them (audio, Wi-Fi, power, displays...) |
| `ColorProfiles.cs` | screen color profiles |
| `Glass.cs`, `Outside.cs` | frosted glass for windows and menus; closing menus when you click outside |
| `AtlasGlass.cs`, `AtlasLights.cs`, `AtlasWpf.cs`, `WindowLights.cs` | how the glass and the traffic lights are drawn, and what the lights do |
| `Shell.cs` | icons (via `IShellItemImageFactory`, or the 256px logo inside a Store app's package), installed apps, open windows, wallpaper |
| `App.cs` | startup, settings, taskbar hiding, reserved screen space, hotkey, window events |
| `LoginItem.cs` | opening at login: the sign-in task, the Run entry, and what Windows really does with them |
| `Theme.cs`, `Art.cs` | light/dark palette and control templates, built-in vector icons |
| `Native.cs` | Win32 interop |

The blur uses the original capture-based implementation, with live glass enabled by default. It uses `SetWindowDisplayAffinity` to avoid capturing itself, samples at quarter size about 12 times a second, and box-blurs only when the picture changes. Sampling windows can therefore disappear from screenshots and recordings. Turning Live glass off uses wallpaper frost without a capture loop or capture exclusion. Wallpaper frost is also the fallback when capture exclusion is unavailable. Launchpad, Spotlight and Stacks blur an opening snapshot. The animation loop only runs while something is moving.

The experimental v0.2.0-preview.1 update was withdrawn after a glass regression. The glass renderer uses the v0.1.2-preview.2 implementation, with its original live-glass default. The restored installed version was confirmed working before the Workspace features were added. The withdrawn implementation remains recoverable in Git history.

Display geometry uses the app's existing system-DPI WPF coordinate space, including negative screen origins. A dock is created on each connected display by default. Each HWND is initially created on its target display before registering its appbar, so Explorer reserves space on the correct monitor. Closed docks release appbars, timers, event subscriptions and popup windows. The menu bar remains on the selected display; per-monitor DPI awareness is not enabled.

## Not done yet

Packaged icon-theme collections (individual custom icons are available in Dock Studio), and animations for other apps' windows when they first open (Windows won't let GlassDock hide another app's window while it animates). Pull requests are welcome.

## License

MIT. GlassDock isn't affiliated with Microsoft, Apple or MyDockFinder. The Windows mark belongs to Microsoft; the other built-in icons are original vector drawings. The rendered wallpapers in `wallpapers/` are original artwork made with Blender for GlassDock (`wallpapers/render.py`); the photo wallpapers are from Wikimedia Commons under CC BY-SA 4.0, credited in `wallpapers/CREDITS.md`.

The Liquid Glass lens (`src/LiquidGlass.cs`) is a port of the refraction, dispersion and interactive-highlight techniques from [Kyant0/AndroidLiquidGlass](https://github.com/Kyant0/AndroidLiquidGlass), Copyright 2025 Kyant, used under the Apache License 2.0 ([licenses/AndroidLiquidGlass-LICENSE.txt](licenses/AndroidLiquidGlass-LICENSE.txt)).
