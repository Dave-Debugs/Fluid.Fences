# Changelog

All notable changes to Fluid Fences are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project follows [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [2.5.0] - 2026-12-20

### TL;DR
- **37 Widescreen 16:9 Animated Themes**: Replaced the older procedural loops with 37 dark and light 16:9 animated scenes with paired static hero artwork, surface rim styles, and WCAG-checked color palettes.
- **Full Video Visible at Any Fence Size**: Background animations scale proportionally inside wide, tall, square, or edge-docked fences with feathered edges so nothing gets cropped off screen.
- **Live Hover Previews in Settings**: Hover any theme card in Settings -> Themes to preview its animated video loop inside the gallery before applying it.
- **Lock Fences & Title Alignment**: Lock fence positions/resizes/merges globally, and align fence titles Left, Center, or Right per fence or across all fences.

### Added
- Added 37 widescreen `16:9` (`960x540`, `24` fps, H.264 Main `yuv420p`) animated themes with paired static hero artworks, surface rim chrome (`LiquidGlass`, `Lacquer`, `Porcelain`, `Obsidian`, `Prism`), and WCAG-audited dark and light color tokens (`abyssal-biolume`, `alabaster-caustics`, `amethyst-geode`, `aurora-fjord`, `bioluminescent-mangrove`, `bonsai-fireflies`, `celadon-incense`, `celestial-astrolabe`, `champagne-travertine`, `crimson-lacquer`, `cyber-terrarium`, `deep-reef-kelp`, `desert-dune-mirage`, `dichroic-obsidian`, `ember-hearth`, `emerald-conservatory`, `glacial-lava`, `horology-brass`, `iridescent-opal`, `kintsugi-noir`, `kyoto-matcha`, `kyoto-rain`, `liquid-mercury`, `lofi-neon-window`, `nixie-chronograph`, `nordic-glacier`, `onsen-moonlight`, `prismatic-caustics`, `rose-quartz-silk`, `sakura-porcelain`, `snowy-pine-cabin`, `solar-corona`, `sumi-mist`, `sunlit-limestone`, `synth-monolith`, `velvet-amethyst`, `volcanic-basalt`).
- Added `FenceTitleLayout` and per-fence `TitleAlignment` (`Left`, `Center`, `Right`) under `View -> Title Alignment` and `Settings -> Fences`, plus a global default and `Apply to all` button under `Settings -> General`.
- Added global `Lock Fences` toggle (`GlobalConfig.LockFences`, `App.SetLockFences`) in the tray menu, fence context menu, and `Settings -> General` to block dragging, resizing, `Ctrl + Arrow` edge snapping, and header merging while keeping roll-up and tab switching active.
- Added `BackgroundMediaLayout` (`Compute`, `ResolveHorizontalAnchor`, `CreateFeatherMask`) to fit widescreen and custom background videos proportionally within the visible fence body (accounting for top, bottom, left, or right docked headers) with cached frozen `LinearGradientBrush` opacity feathering.
- Added live animated hover video previews to `ThemeSwatchTemplate` in `SettingsWindow` using a single reusable `MediaElement` attached on `MouseEnter` and torn down on `MouseLeave`, tab switch, catalog reload, and window close.
- Added `ThemeCatalog.ResolveLoopPath` (with Oklab nearest-theme loop fallback for loop-less custom themes), `ThemeCatalog.RetiredBuiltinIds` auto-purge/migration (`dichroic-obsidian` default), Inno Setup `2.5.0` packaging (`installer/FluidFences.iss`), and expanded xUnit tests (`169` passing tests).

### Changed
- Retired the 30 older procedural loop themes in favor of the 37 widescreen 16:9 animated scenes, automatically migrating saved `v2.4.2` retired theme IDs and missing loop paths to `dichroic-obsidian` and removing stale `%LOCALAPPDATA%\DesktopFences\Themes` copies on reload.
- Simplified the Themes gallery filter to `All`, `Dark`, and `Light` (removing the duplicate `New Collection` section), removed the `LIVE` corner badge from theme cards, aligned artwork to the right inside gallery cards, and expanded theme search to match `Collection` and `Description`.
- Updated `installer/FluidFences.iss` to remove stale `{app}\Assets\Loops\*.mp4` and `{app}\Assets\Artwork\*.jpg` files during in-place upgrades from `v2.4.2`.

### Fixed
- Fixed fresh installs and uninitialized configs loading fences with an empty `BackgroundMediaPath` until Settings was opened and a theme was manually clicked.
- Fixed `ApplyMediaToOpenFences` in `SettingsWindow` resetting `RollUpAnimation` back to `Smooth` whenever a theme or media opacity slider changed.
- Fixed `ApplyThemeById` and `PersistThemeIdAsync` retaining stale `BackgroundMediaPath` values when switching to a theme with no media loop, synchronized selection clearing across `DarkThemeGallery` and `LightThemeGallery`, and guarded `BackgroundMedia_MediaEnded` against resuming playback while rolled up with `PauseMediaOnRollup` enabled.
- Fixed frozen brush modification crashes during animated theme transitions (`ThemeEngine.UpdateTransitionBrush`).

## [2.4.2] - 2026-12-06

### TL;DR
- **Fences stay put on `Win+D`**: Pressing Show Desktop (or peeking at the desktop) no longer hides your fences. Use `Ctrl+Alt+Z` (Zen Mode) whenever you actually want them out of the way.
- **Smoother & lighter**: Faster startup and theme switching, less memory used, and wallpaper color matching no longer freezes the screen while updating.
- **Easier to navigate**: Use your keyboard (arrow keys, `Enter`, `F2`) inside fences, scroll overflowing fence tabs with your mousewheel, and get cleaner alignment across mixed-DPI monitors.
- **Safer & more reliable**: Deleting your last fence no longer closes the tray app, Settings tabs and scrolling behave properly, and shortcut/updater security checks are tighter across the board.

### Added
- Added desktop shell pinning (`DesktopShellPinService`) so fences remain visible on the desktop when pressing `Win+D` (Show Desktop) or hovering Aero Peek across Windows 10 and Windows 11 (24H2+), with automatic re-pinning on wallpaper changes, taskbar visibility toggles, and Explorer restarts (`TaskbarCreated`).
- Added push/PR Continuous Integration workflow (`.github/workflows/ci.yml`), `global.json` SDK pin, and `Core/AppJsonContext.cs` source-generated `System.Text.Json` serialization contexts.
- Added keyboard accessibility for fence items (`Focusable`, `Enter`/`Space` launch, `F2` rename, arrow-key navigation), `TabBarScroller` horizontal wheel panning, and focus rings on Settings `AccentButton` and `ThemeTabPillButton`.
- Added unit and regression tests covering desktop shell pinning, `.lnk`/`.url` boundary checks, vault restoration, reserved device names, theme migration, `HexToBrushConverter`, contrast auditing, JSON contexts, and packaged asset/BAML verification (`129` total passing tests).

### Changed
- Fixed `App` shutdown mode (`OnExplicitShutdown`) so deleting the last fence keeps the tray application alive, synced fence body/DWM acrylic tint on animated theme switches, and offloaded uncached `AutoMatch` wallpaper sampling and cached delete-restore flags off the UI thread.
- Synchronized `ThemeCatalog` mutations and snapshot reloads, serialized fence deletion/merge cleanup with `_saveGate`, hardened `MainWindow` portal timers and `async void` exception handling, and reduced allocations in `WallpaperSampler`, `ThemeEngine`, and `FenceVaultService`.
- Cleaned up `DesktopFences.csproj`, `app.manifest`, `.editorconfig`, and `.github/workflows/publish-nuget.yml` so `dotnet pack` emits a single tagged `.nupkg` without dual-packing or version drift.

### Fixed
- Fixed by-value `NativeSize` marshalling in `IShellItemImageFactory.GetImage`, signed integer wraparound in `ShellLinkParser.ParseLnkBytes`, section-scoped first-match `.url` parsing, and trailing-dot/UNC `WorkingDirectory` launch checks.
- Fixed manual redirect host validation in `Updater`, mixed-DPI fence restore/drag/tear-off positioning, Settings single-instance `"Edit Color..."` tab routing, `FenceListBox` wheel scrolling, gallery keyboard focus rings, and `HomeLogoAnim` corner clipping.

## [2.4.0] - 2026-11-19

### Added
- Upgraded target framework from `.NET 8` (EOL) to `.NET 10` LTS (`net10.0-windows`) and moved the `DesktopFences.Tests` xUnit suite into `tests/DesktopFences.Tests` with CI test runs and isolated `%TEMP%` config sandboxing.
- Added `ShellLinkParser` for `.lnk` and `.url` files instead of `WScript.Shell` COM calls, preventing STA/MTA deadlocks and closing `.lnk` UNC/NTLM leaks and Folder Portal launch-warning bypasses.
- Fixed Fence Delete Undo in Settings via deferred deletion (`CommitPendingDeletions`) and deferred theme media cleanup on Theme Delete Undo.

### Changed
- Removed ~33.5 MB of unused assets (including a 6.11 MB unreferenced PNG embedded inside `FluidFences.dll`) and removed the old `DaveDebugs` updater fallback URL.
- Replaced `VisualBrush` `OpacityMask` clipping on fence background media with `RectangleGeometry` clipping and added `MediaFailed` error handling.
- Moved theme archive import/export, Folder Portal reconnect checks, and search filtering off the UI thread; added 100ms search debounce, 200ms media opacity slider debounce, frozen brush caching, bounded LRU icon cache, `FrozenDictionary` theme catalog snapshots, sRGB-to-linear lookup table, and lower-allocation K-means palette extraction.
- Updated `ConfigStore` so transient I/O errors retry instead of backing up and overwriting user settings; only malformed JSON creates `.corrupt.bak` backups.
- Routed app and theme logs through a shared thread-safe writer with 2 MB log rotation and `#if DEBUG` gating on verbose WPF trace output.
- Updated Win32 P/Invokes (`GetWindowLong*`, `SetWindowLong*`, `SHDefExtractIconW`, `SHFileOperationW`, `SystemParametersInfoW`, `SendMessageTimeoutW`) to source-generated `[LibraryImport]`.

### Fixed
- Restored `Archives` and `Code & Scripts` categories in `AutoOrganizeService` so all 7 categories work again.
- Prevented `RemoveFileFromVaultAndList` from recycling files stored outside the fence vault, and blocked DOS reserved device names and dotted directory name collisions in `FenceVaultService`.
- Fixed Updater redirect URI checks (`response.RequestMessage.RequestUri`), `ThemeCatalog` built-in ID shadowing, zip entry size accounting, and delete path containment checks.
- Fixed mixed-DPI docking and drag coordinates, single-pass `WndProc` monitor snapping, Left-docked rolled-up dragging, `LostMouseCapture` recovery, `Escape` tab tear-off cancellation, `Ctrl+Drag` copy behavior, right-click context menus, and `Ctrl+<Key>` shortcuts inside text boxes.
- Fixed `ShowSearch`, `Opacity`, `RollUpAnimation`, and `AnimationStyle.None` settings updates, Settings `FenceListBox` wheel scrolling, `AlphaCheckerboard` 8x8 tiling, cross-fence pending color save conflicts, and stale `CustomToken.*` resource cleanup.

## [2.3.6] - 2026-10-31

### Added
- Real-time Windows 11 DWM accent border synchronization in Settings (`DwmSetWindowAttribute` with `DWMWA_BORDER_COLOR`), updating immediately when a theme is picked without needing focus changes.
- Auto-Organize confirmation prompt before moving desktop files into category fences.
- Unit test coverage for `AutoOrganizeService`, `FenceVaultService`, and `ThemeUtility`.

### Changed
- Expanded fence resize borders to 8 DIPs and corners to 14x14 DIPs so edges are easier to grab.
- Set the rolled-up fence hover collapse delay to 150ms to prevent flicker while resizing.
- Fixed window-close concurrency deadlocks during shutdown.
- Fixed wallpaper dominant color sampling contention across multi-monitor setups.
- Cleaned up IDE code-style warnings and added `.editorconfig` rules for clean Visual Studio and CLI builds.

## [2.3.5] - 2026-10-12

### Added
- Smart Multi-Fence Auto-Organize: automatically sorts desktop files into separate fences by file type (`Shortcuts & Apps`, `Documents`, `Images`, `Media`, `Archives`, `Code & Scripts`, and `Other Files`) while honoring custom per-fence extension rules, accessible from both the fence menu and the system tray icon.
- Direct GitHub (`Dave-Debugs`) button on the Settings Home page (`https://github.com/Dave-Debugs`).
- xUnit test suite (`DesktopFences.Tests`) covering OKLCH color space math, WCAG contrast ratios, deterministic K-means palette extraction, theme generation, path-traversal protection, zip-bomb defense, and concurrent `ConfigStore` updates.
- Full UI Automation (`AutomationId` and `Name`) coverage across fences, tabs, icons, and Settings navigation for automated E2E testing.

### Changed
- Migrated repository, package metadata, built-in theme author credits, installer URLs, and auto-updater endpoints to `Dave-Debugs`.
- Added strict `ThemeCatalog` import/save path validation, streaming `.fftheme` decompression limits, and `ThemeEngine` custom token allowlists.
- Synchronized STA `WScript.Shell` COM access, fixed `Window_Loaded` HWND recreation ordering, cancelled stale Folder Portal watchers on tab switches, and converted `ConfigStore` and `WallpaperSampler` to true async I/O.

## [2.2.0] - 2026-09-11

### Added
- Complete catalog of 30 modern flagship themes categorized across Dark, Light, Warm, Pastel, and Vibrant palettes.
- Categorized Themes dashboard featuring a dedicated Dark / Light mode selector bar and section header bars.
- Dual-mode procedural motion engine delivering seamless 30fps H.264 video loops with watercolor alpha compositing on light canvases and additive glow on dark canvases.
- Guaranteed 100% WCAG AAA multi-surface readability standards across light, gray, and dark desktop backdrops.
- Persistent auto-sorting when files are dropped into a fence: dropping new files now preserves and applies the fence's active sort method (`Name`, `Date Modified`, `Size`, `Type`).
- Active visual checkmarks on the selected sort mode under `View -> Sort By` and icon size under `View -> Icon Size` in fence context menus.
- Clean IPC application shutdown mechanism via named event `Local\FluidFences.Exit` and `--exit` command-line switch, coordinated with Inno Setup installer.
- Security confirmation dialog before executing scripts or executables (.exe, .msi, .bat, .cmd, .ps1, etc.) from Folder Portals.
- Architecture-specific 32-bit and 64-bit safe `SHFILEOPSTRUCT` Win32 definitions.
- Automated backup creation (`.corrupt.bak`) upon encountering malformed or corrupted configuration files.
- Media file extension whitelist (`.mp4`, `.webm`, `.jpg`, `.jpeg`, `.png`, `.gif`, `.bmp`, `.webp`) for imported themes.
- Direct donation link and verified high-error-correction QR code for Venmo (@Davedebugs).

### Changed
- Converted Per-Monitor DPI coordinate transforms using `PointFromScreen` in `ClampToScreen` and Ctrl+Arrow snapping, eliminating off-screen shifting on mixed-DPI secondary monitors.
- Cached screen working areas in `WndProc` during `WM_WINDOWPOSCHANGING` to eliminate continuous `EnumDisplayMonitors` allocation storms during fence drags.
- Added thread-safe 2.0-second cache for wallpaper dominant color sampling with explicit display settings invalidation.
- Removed unbuffered `FirstChanceException` file logging on `debug_exceptions.log` that caused disk lock contention storms.
- Replaced unmanaged heap memory allocation in window acrylic blur effects with stack-allocated structs, eliminating memory leak hazards.
- Converted layout snapshots and disk persistence routines to use unique GUID temporary files, preventing write collisions.
- Enhanced Updater checksum verification to support multi-asset GNU and BSD style manifests, with asynchronous download streaming.

### Fixed
- Fixed bloated translucent acrylic border/frame around fence context menus caused by unnecessary Win32 HWND blur hooks.
- Fixed fence item rename failures and reverts caused by orphaned storage shortcut collisions and case-only rename conflicts.
- Fixed item selection and focus loss when renaming fence items.
- Fixed WIC native image loader errors in `error.log` by removing `.ico` from image extensions, letting shell extractors natively handle multi-frame icons.
- Guarded against remote UNC SMB paths in `.url` shortcut `IconFile` extraction to prevent potential NTLM hash leaks.
- Fixed directory rename bug where dots in directory names were stripped as file extensions.
- Fixed Folder Portals to enumerate both files and subdirectories (`GetFileSystemEntries`).
- Fixed `SetMergeHighlight` mouse position bounds test using native `this.IsMouseOver`.
- Fixed a potential deadlock in `FileSystemWatcher.Error` by dispatching asynchronously to the UI thread.
- Fixed an issue where `OnClosing` could abort Windows shutdown or restart sequences.
- Fixed thumbnail generation failure caused by improper COM wrapper release on `.NET 8` source-generated interfaces.
- Fixed cross-thread UI collection mutation in `ThemeCatalog.SaveAsync`.
- Removed modification of undocumented system Explorer registry keys (`Explorer\Serialize`).
- Blocked path traversal attempts in file renaming.

## [2.0.5] - 2026-08-12

### Added
- Automated CI/CD pipeline to build and publish the FluidFences NuGet package.

### Changed
- Rebuilt the Settings window list selection logic using a custom data class to correctly render the native ModernWpf/Wpf.Ui container, restoring hover effects and full-width click hitboxes.

### Fixed
- Fixed an issue where clicking on a rolled-up fence after disconnecting a multi-monitor display could cause the window to instantly teleport off-screen and disappear.

## [2.0.0] - 2026-07-23

The biggest release since the project started. The theming layer was rebuilt from
scratch, the app has a new look, and installing and updating are now handled by a
proper Windows installer. Installs in place over 1.3.x and keeps your fences, tabs,
and settings.

### Added
- New theming engine. Themes are generated from a shared set of design tokens rather
  than fixed color values, so a preset can be refined later and existing users pick up
  the improvement instead of being frozen on their first selection.
- Animated backgrounds on every theme.
- Auto-Match to wallpaper. Samples the current desktop wallpaper, builds a palette from
  it, and tints your fences to match. Fences follow when the wallpaper changes.
- New application icon and refreshed settings dashboard, with an animated logo on the
  Home page.
- Windows installer. Upgrades an existing 1.3.x install in place, offers to start with
  Windows, and asks before removing saved data on uninstall.

### Changed
- The app now ships as a self contained build, so no separate .NET runtime install is
  required.
- Auto-updater rewritten. It downloads the signed installer, verifies it with a SHA-256
  checksum before running anything, installs silently, and relaunches.
- The reported version is read directly from the build so it cannot drift out of sync.

### Fixed
- Wallpaper sampling on multi-monitor systems and when displays are changed at runtime.
- Fixed edge cases in Folder Portals and the underlying file operations.
- The app recovers cleanly from a corrupt or truncated config file instead of failing
  to start.
- The start-with-Windows entry is repointed correctly after an upgrade or a change of
  install location.
- General stability and security pass across the codebase, plus removal of dead code.

## [1.3.6]

- Hotfix: corrected auto-updating for installations under Program Files.

## [1.3.0]

- Added tabs, the in-app updater, and a range of UI enhancements.

## [1.2.5]

- Stability, security, and MVVM refactor. Async file I/O and modular native interop.
