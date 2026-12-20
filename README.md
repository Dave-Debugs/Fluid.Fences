# Fluid Fences

**Keep your Windows desktop clean, organized, and beautiful.**

**Fluid Fences** is a fast, lightweight, open-source desktop organizer for Windows 10 and 11. It lets you group your desktop shortcuts, files, and folders into sleek, translucent glass containers ("fences") that stay right on your wallpaper.

![Version](https://img.shields.io/badge/version-2.5.0-blue.svg)
![License](https://img.shields.io/badge/license-GPLv3-blue.svg)
![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20(64--bit)-0078D6)
![WCAG AAA](https://img.shields.io/badge/accessibility-100%25%20WCAG%20AAA-brightgreen.svg)

---

## What's New in v2.5.0

- **37 Widescreen 16:9 Animated Themes**: Replaced the older procedural loops with 37 dark and light 16:9 animated scenes (including Dichroic Obsidian, Crimson Lacquer, Celestial Astrolabe, Onsen Moonlight, Glacial Lava, Bonsai Fireflies, Sakura Porcelain, Aurora Fjord, and Champagne Travertine), each paired with static artwork, custom surface rim styles (Liquid Glass, Lacquer, Porcelain, Obsidian, Prism), and WCAG-checked palettes.
- **Uncropped Responsive Video Scaling (`BackgroundMediaLayout`)**: Widescreen background animations and custom `.mp4` loops scale proportionally inside any fence size or aspect ratio (wide, tall, square, or edge-docked) with feathered edge blending so subjects never get sliced off.
- **Live Hover Previews in Settings**: Hover over any theme card in `Settings -> Themes` to preview its animated video loop right inside the gallery before applying it.
- **Lock Fences**: Lock fence positions, resize edges, `Ctrl + Arrow` edge snapping, and header merging from the system tray menu, any fence menu, or `Settings -> General` while keeping roll-up and tab switching active.
- **Fence Title Alignment (`Left` / `Center` / `Right`)**: Align fence titles per fence via `View -> Title Alignment` or `Settings -> Fences`, or set a default alignment and apply it across all fences in one click.

---

## What's New in v2.4.2

- **Win+D & Aero Peek Persistence**: Fences stay anchored to the desktop shell across Windows 10 and Windows 11 (including 24H2+), remaining visible when pressing `Win+D` (Show Desktop) or hovering Aero Peek while normal application windows still layer cleanly above them and Zen Mode continues hiding them on demand.
- **Lifecycle, Navigation & DPI Fixes**: Fixed deleting the last fence exiting the tray app, synchronized fence body and acrylic colors during animated theme changes, enabled keyboard navigation (`Enter`/`Space`/`F2`/arrows) for fence items, added horizontal mousewheel scrolling for overflowing fence tabs, and improved mixed-DPI fence restore, dragging, and tab tear-off positioning.
- **Performance & Memory Reduction**: Added source-generated `System.Text.Json` contexts, pooled wallpaper path and multi-frame sampling buffers, reused theme transition brushes across frames, moved uncached auto-match wallpaper sampling off the UI thread, and updated `SanitizeFenceId` with `SearchValues`.
- **Security, CI & Test Suite Expansion**: Fixed `IShellItemImageFactory.GetImage` by-value ABI marshalling, hardened `.lnk`/`.url` parsing and updater redirect checks, streamlined release NuGet packaging (`publish-nuget.yml` + `ci.yml`), pinned `.NET 10` in `global.json`, and expanded the test suite to `129` passing tests.

---

## What's New in v2.4.0

- **Upgraded to .NET 10 LTS**: Moved the app and CI builds from .NET 8 to .NET 10 LTS, updated Win32 interop to source-generated `[LibraryImport]`, and included the unit test suite (`99` tests) directly in the repo.
- **Smaller Binary & Faster UI**: Cleaned out over 33 MB of unused assets (bringing `FluidFences.dll` down from 6.68 MB to 593 KB), moved theme archive import/export and Folder Portal reconnect checks off the UI thread, and sped up palette extraction, icon loading, brush caching, and background video clipping.
- **Security & Config Safety Fixes**: Replaced `WScript.Shell` COM calls with a managed `.lnk`/`.url` parser that blocks UNC/NTLM leaks and Folder Portal warning bypasses, added strict theme archive size checks, verified updater redirects, removed the old fallback updater URL, and made sure transient file lock errors don't overwrite your config.
- **Bug & Multi-Monitor Fixes**: Restored missing `Archives` and `Code & Scripts` categories in Auto-Organize, fixed Fence and Theme Delete Undo in Settings, fixed mixed-DPI screen docking/snapping, fixed `Ctrl+Drag` file copying and `Escape` when tearing off tabs, and added 2 MB log rotation.

---

## What's New in v2.3.6

- **Fence Resizing & Roll-Up Timing**: Expanded edge resize handles to 8 DIPs (14x14 DIPs on corners) and set the roll-up hover delay to 150ms so grabbing edges doesn't accidentally collapse the fence.
- **Instant Windows 11 Border Color Updates**: The Settings window border now updates right away via DWM when you pick a theme without needing to click away and back.
- **Auto-Organize Confirmation**: Added a confirmation prompt before sorting desktop files into category fences.
- **Shutdown & Wallpaper Fixes**: Fixed close-time race conditions and multi-monitor wallpaper sampling locks.
- **Code Cleanup & Tests**: Cleared compiler and IDE analyzer warnings and expanded unit test coverage across core services.

---

## What's New in v2.3.5

- **Smart Multi-Fence Auto-Organize**: One click sweeps your cluttered desktop and automatically sorts your files into separate fences by file type (**Shortcuts & Apps**, **Documents**, **Images**, **Media**, **Archives**, **Code & Scripts**, and **Other Files**) while respecting any custom extension rules you've set.
- **30 Built-In Animated & Glass Themes**: Switch instantly between **17 Dark & Cyber** themes and **13 Light, Warm & Pastel** themes, each paired with a smooth 30fps looping background animation.
- **Generate a Theme from Your Wallpaper**: Sample your current desktop wallpaper (even animated wallpapers) with one click to build a custom, contrast-checked theme that matches your setup.
- **Faster, Safer & More Reliable**: Upgraded file sorting performance, smoother multi-monitor DPI handling, stronger security checks for Folder Portals and theme packages, and moved to the official **[Dave-Debugs](https://github.com/Dave-Debugs/Fluid.Fences)** GitHub home.

---

## Key Features at a Glance

| Feature | What It Does |
| :--- | :--- |
| **Smart Auto-Organize** | Pulls loose files off your desktop and neatly sorts them into separate fences based on file type (or your own custom file extension rules). |
| **Tabbed Fences** | Add multiple tabs to a single fence to group projects together. Drag a tab out to turn it into its own fence, or drop one fence onto another to merge them. |
| **Folder Portals** | Mirror any folder on your PC (like *Downloads* or *Projects*) directly on your desktop without moving the original files. |
| **37 Themes + Motion Loops** | Pick from 37 built-in 16:9 dark and light animated themes with hover previews, custom `.mp4` / Wallpaper Engine loop support, and adjustable opacity. |
| **Title Alignment** | Align each fence title Left, Center, or Right from `View -> Title Alignment` or Settings, or set a default for all fences. |
| **Lock Fences** | Lock fence positions, resize handles, and header merging from the tray menu, any fence menu, or Settings while keeping roll-up and tab switching active. |
| **Auto-Match Wallpaper** | Automatically tints your fences to match your desktop wallpaper, and updates when your wallpaper changes. |
| **Ghost Mode & Roll-Up** | Keep fences invisible until you hover over them (**Ghost Mode**), or double-click any fence's title bar to roll it up into a compact strip. |
| **Zen Mode (`Ctrl+Alt+Z`)** | Instantly hide or show all fences on your desktop with a single keyboard shortcut. |
| **Layout Snapshots** | Save your exact fence positions and sizes across all monitors and restore them anytime with one click. |

---

## Quick Start Guide

Fluid Fences lives quietly in your **Windows System Tray** (bottom-right corner near the clock).

### 1. Organize Your Desktop in One Click
- Right-click the **Fluid Fences tray icon** (or click the **menu button** on any fence) and select **Auto-Organize Desktop**.
- Fluid Fences will automatically group your desktop items into clean, separate fences by category:
  - **Shortcuts & Apps** (`.lnk`, `.url`, `.exe`, `.msi`)
  - **Documents** (`.pdf`, `.docx`, `.xlsx`, `.pptx`, `.txt`, `.csv`, `.md`, etc.)
  - **Images** (`.png`, `.jpg`, `.gif`, `.webp`, `.svg`, `.psd`, etc.)
  - **Media** (`.mp4`, `.mkv`, `.mov`, `.mp3`, `.wav`, `.flac`, etc.)
  - **Archives** (`.zip`, `.rar`, `.7z`, `.tar`, `.gz`, `.iso`, etc.)
  - **Code & Scripts** (`.cs`, `.py`, `.js`, `.ts`, `.html`, `.json`, `.ps1`, etc.)
  - **Other Files** (anything else)
- Want custom rules? Open **Settings -> Customize Fence** and type any extensions you want that specific fence to collect (e.g., `.blend, .fbx`).

### 2. Everyday Fence Controls
- **Create a Fence**: Right-click the tray icon -> **Create New Fence** (or use a fence's `Menu -> Create New` option).
- **Add Files**: Drag and drop any file, folder, or shortcut straight into a fence.
- **Rename Anything**:
  - **Fence Title**: Single-click the fence title text (or edit it in Settings -> Fences).
  - **Tab Title**: Double-click the tab name.
  - **Item Name**: Single-click an icon's text label (or right-click the icon -> **Rename**).
- **Roll Up / Unroll**: Double-click a fence's empty header bar to collapse it into a thin title bar.
- **Dock to Screen Edges**: Drag a fence to the edge of your monitor (or press `Ctrl + Arrow Keys`) to snap it cleanly.
- **Lock Fences**: Toggle **Lock Fences** from the tray menu, a fence menu, or Settings -> General to prevent accidental moves, resizes, or merges.
- **Align Titles**: Right-click a fence header and open `View -> Title Alignment` to pick **Left**, **Center**, or **Right** (or apply it to all fences at once).

### 3. Tabs, Merging & Folder Portals
- **Add a Tab**: Click the **`+`** button on a fence's tab bar (or press `Ctrl + T`, or use `Menu -> Create New -> New Tab Inside This Fence`).
- **Separate a Tab**: Drag any tab off the tab bar and drop it onto your desktop to turn it into a standalone fence.
- **Merge Two Fences**: Drag one fence's header onto another fence until it highlights, then release to combine them into tabs.
- **Create a Folder Portal**: Right-click the tray icon -> **Create Folder Portal...** and pick any folder on your computer to view and manage its contents live on your desktop.

### 4. Change Themes & Colors
1. Double-click the **Fluid Fences tray icon** to open **Settings**.
2. Go to the **Themes** tab to browse all 37 built-in **Dark** and **Light** themes (hover any card to preview its video loop), or click **Generate from desktop** to build a theme from your current wallpaper.
3. Want one specific fence to stand out? Go to **Fences** to give an individual fence its own custom color, opacity, or **Auto-match wallpaper colour** tint.

---

## Keyboard & Mouse Shortcuts

| Shortcut / Action | Result |
| :--- | :--- |
| **`Win + D`** *(Show Desktop)* | Fences stay visible on the desktop (use **`Ctrl + Alt + Z`** for Zen Mode when you want to hide all fences) |
| **`Ctrl + Alt + Z`** *(or `Ctrl + Shift + Z`)* | Toggle **Zen Mode** (hide/show all fences) |
| **`Ctrl + F`** | Search inside the focused fence |
| **`Ctrl + T`** | Create a new tab in the focused fence |
| **`F10`** | Open the fence menu |
| **Double-click fence header** | Roll up or unroll the fence |
| **`Ctrl + Arrow Keys`** | Snap the active fence to the top, bottom, left, or right edge of your screen |
| **Drag fence header onto another fence** | Merge the dragged fence into the target fence as new tabs |
| **`F2`** | Rename the selected item |
| **`Delete`** | Remove selected items from the fence |

---

## Installation

1. Download the latest **`FluidFences-2.5.0-Setup.exe`** installer from the [Releases page](https://github.com/Dave-Debugs/Fluid.Fences/releases).
2. Run the installer and launch **Fluid Fences**.

- **No extra downloads needed**: The installer is 100% self-contained (you do not need to install .NET separately).
- **Safe upgrades**: Installing a new version updates in place and keeps all of your existing fences, tabs, files, and settings intact.
- **Requirements**: Windows 10 or Windows 11 (64-bit).

---

## Building from Source

To build Fluid Fences yourself, install the **.NET 10 SDK** (or Visual Studio 2026) and run:

```powershell
git clone https://github.com/Dave-Debugs/Fluid.Fences.git
cd Fluid.Fences
dotnet build DesktopFences.csproj -c Release
```

To run the automated unit test suite:

```powershell
dotnet test tests/DesktopFences.Tests/DesktopFences.Tests.csproj -c Release
```

---

## Support & Feedback

Found a bug or have an idea for a new feature? Open an issue on our [GitHub Repository](https://github.com/Dave-Debugs/Fluid.Fences/issues).

If Fluid Fences helps keep your desktop organized and you'd like to support the project:

<a href="https://www.buymeacoffee.com/davedebugs" target="_blank"><img src="https://cdn.buymeacoffee.com/buttons/v2/default-violet.png" alt="Buy Me a Coffee" height="60" width="217" style="height: 60px !important;width: 217px !important;" ></a>

- **Venmo**: [@Davedebugs](https://account.venmo.com/u/davedebugs)

---

## License

Fluid Fences is free and open-source software licensed under the **GNU General Public License v3.0 (GPL-3.0)**.

Copyright (c) 2026 [Dave-Debugs](https://github.com/Dave-Debugs) (David Daniel)

---

## Keywords

Desktop organization, desktop, stardock, fencesclone, fences, desktop fences, opensource, fencesalternative, Fluid Fences, Windows desktop organizer, Stardock Fences alternative, desktop icon organizer.
