using Microsoft.Win32;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DesktopFences
{
    public sealed partial class MainWindow : Window, IDisposable
    {
        private static readonly System.Collections.Frozen.FrozenSet<string> _imageExtensions = System.Collections.Frozen.FrozenSet.ToFrozenSet(
            [".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tiff", ".webp"], StringComparer.OrdinalIgnoreCase);

        private static readonly QuarticEase _easeInOutQuart = CreateFrozenQuarticEase(EasingMode.EaseInOut);
        private static readonly QuarticEase _easeOutQuart = CreateFrozenQuarticEase(EasingMode.EaseOut);
        private static readonly BounceEase _easeOutBounce = CreateFrozenBounceEase();
        private static readonly RotateTransform _rotateLeft = CreateFrozenRotate(-90);
        private static readonly RotateTransform _rotateRight = CreateFrozenRotate(90);
        private static readonly ConcurrentDictionary<string, BitmapImage> _artworkCache = new(StringComparer.OrdinalIgnoreCase);

        private static QuarticEase CreateFrozenQuarticEase(EasingMode mode)
        {
            var e = new QuarticEase { EasingMode = mode };
            e.Freeze();
            return e;
        }

        private static BounceEase CreateFrozenBounceEase()
        {
            var e = new BounceEase { Bounces = 2, Bounciness = 2, EasingMode = EasingMode.EaseOut };
            e.Freeze();
            return e;
        }

        private static RotateTransform CreateFrozenRotate(double angle)
        {
            var rt = new RotateTransform(angle);
            rt.Freeze();
            return rt;
        }

        private static System.Drawing.Rectangle[]? _cachedWorkingAreas;
        private static readonly object _workingAreaLock = new();

        public static void InvalidateScreenCache()
        {
            lock (_workingAreaLock)
            {
                _cachedWorkingAreas = null;
            }
        }

        private static System.Drawing.Rectangle[] GetCachedWorkingAreas()
        {
            lock (_workingAreaLock)
            {
                if (_cachedWorkingAreas == null)
                {
                    var screens = System.Windows.Forms.Screen.AllScreens;
                    var areas = new System.Drawing.Rectangle[screens.Length];
                    for (int i = 0; i < screens.Length; i++)
                    {
                        areas[i] = screens[i].WorkingArea;
                    }
                    _cachedWorkingAreas = areas;
                }
                return _cachedWorkingAreas;
            }
        }

        public enum DockState { Floating, Top, Bottom, Left, Right }

        private readonly DispatcherTimer _saveTimer = new();
        private readonly DispatcherTimer _portalDebounceTimer = new();
        private readonly List<DispatcherTimer> _tabDragTimers = [];
        private readonly DispatcherTimer _rollUpDebounceTimer = new();
        private readonly DispatcherTimer _searchDebounceTimer = new();
        private readonly List<string> _currentFiles = [];
        private readonly List<StackPanel> _selectedItems = [];
        private CancellationTokenSource? _iconLoadCts;
        private IntPtr _cachedHwnd;
        private bool? _ghostTargetHover;
        private ErrorEventHandler? _portalErrorHandler;
        internal bool IsPendingDeletion { get; set; }

        private static readonly SolidColorBrush _fallbackHighlightBrush = CreateFrozenBrush(System.Windows.Media.Color.FromArgb(85, 0, 120, 215));
        // Alpha=0 passes mouse clicks straight through layered WPF windows to Explorer; alpha=1 keeps hit-testing alive when blended.
        private static readonly SolidColorBrush _hitTestBackgroundBrush = CreateFrozenBrush(System.Windows.Media.Color.FromArgb(1, 0, 0, 0));

        private static SolidColorBrush CreateFrozenBrush(System.Windows.Media.Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private SolidColorBrush HighlightBrush =>
            TryFindResource("CustomSelectionFillBrush") as SolidColorBrush
            ?? _fallbackHighlightBrush;

        private readonly SemaphoreSlim _iconSemaphore = new(4, 4);
        private readonly SemaphoreSlim _saveGate = new(1, 1);
        private CancellationTokenSource? _portalCts;

        public string FenceId { get; } = string.Empty;
        private readonly string _saveFilePath = string.Empty;
        public double CurrentIconSize { get; set; } = 48;
        private List<FenceTab> _tabs = [];
        private int _activeTabIndex;
        private bool _hasInjectedTab;
        private System.Windows.Point? _tabDragStartPoint;

        private MainWindow? _hoveredTargetFence;

        private bool _isRolledUp;
        private double _expandedHeight = 300;
        private double _expandedWidth = 250;
        private double _expandedLeft;
        private double _expandedTop;
        private const double HEADER_SIZE = 35;

        public double ExpandedLeft => _expandedLeft;
        public double ExpandedTop => _expandedTop;
        public double ExpandedWidth => _expandedWidth;
        public double ExpandedHeight => _expandedHeight;

        private DockState _dockState = DockState.Floating;
        private bool _isTemporarilyRevealed;
        private string _saveSortMethod = "None";
        private string _titleAlignment = Core.FenceTitleAlignment.Left;
        private bool _isContextMenuOpen;
        private volatile bool _isDeleted;
        private bool _loadFailed;
        private volatile bool _isClosing;
        private string? _pendingPortalPath;
        private bool _resourcesReleased;
        private HwndSourceHook? _wndProcHook;
        private HwndSource? _hwndSource;
        private long _portalRefreshGeneration;
        private System.Windows.Threading.DispatcherTimer? _portalRetryTimer;

        private bool _isPortal;
        private string _portalPath = "";
        private FileSystemWatcher? _portalWatcher;

        private Color _currentFenceColor = Colors.Black;
        private double _currentOpacity = 0.7;
        private bool _autoMatchColor;

        private string _colorSource = FenceColorSource.Theme;

        private bool _globalGhostMode;
        private bool _restoreFilesOnDelete = true;
        private bool _isLocked;
        private int _ghostModeOverride;
        private Core.ThemeSettings _currentTheme = new();
        private Uri? _activeMediaUri;
        private bool _isMediaPlaying;
        private double _activeArtworkWidth;
        private double _activeArtworkHeight;
        private Core.Theming.MediaFeatherMode _cachedFeatherMode = Core.Theming.MediaFeatherMode.None;
        private int _cachedFeatherKey = -1;
        private Brush? _cachedFeatherBrush;
        private string? _cachedChromeStyle;
        private Color _cachedChromePrimary;
        private Color _cachedChromeAccent;
        private Brush? _cachedRimBrush;
        private Brush? _cachedSheenBrush;

        private System.Windows.Point _selectionStartPoint;
        private bool _isDraggingSelectionBox;
        private bool _isManualDragging;
        private System.Windows.Point _manualDragLastMouse;
        private double _manualDragUnSnappedLeft;
        private double _manualDragUnSnappedTop;
        private bool _wasRolledUpBeforeDrag;

        public string FenceTitle
        {
            get => TitleText.Text;
            set
            {
                TitleText.Text = value;
                System.Windows.Automation.AutomationProperties.SetName(this, value ?? string.Empty);
            }
        }
        public string FenceTitleAlignment
        {
            get => _titleAlignment;
            set
            {
                _titleAlignment = Core.FenceTitleLayout.Normalize(value);
                UpdateTitleAlignmentLayout();
            }
        }
        public string FenceSortMethod { get => _saveSortMethod; set => _saveSortMethod = value; }
        public string AutoSortExtensions { get; set; } = "";
        public bool ShowSearch { get; set; } = true;
        public Color FenceColor { get => _currentFenceColor; }
        public double FenceOpacity { get => _currentOpacity; }
        public bool AutoMatchColor { get => _autoMatchColor; set => _autoMatchColor = value; }

        public string ColorSource
        {
            get => _colorSource;
            set { _colorSource = value; ResolveBodyColor(); SaveFenceState(); }
        }
        public int GhostModeOverride { get => _ghostModeOverride; set => _ghostModeOverride = value; }

        private static readonly int TaskbarCreatedMessage = unchecked((int)NativeMethods.RegisterWindowMessage("TaskbarCreated"));

        public IntPtr CachedHwnd => _cachedHwnd;
        public string GetFenceId() { return FenceId; }
        public bool GetIsRolledUp() { return _isRolledUp; }

        public void PinToDesktop()
        {
            if (_cachedHwnd != IntPtr.Zero)
            {
                Core.Services.DesktopShellPinService.PinWindow(_cachedHwnd);
            }
        }

        public void SetShowInTaskbar(bool showInTaskbar)
        {
            this.ShowInTaskbar = showInTaskbar;
            if (_cachedHwnd != IntPtr.Zero)
            {
                if (!showInTaskbar)
                {
                    IntPtr exStyle = NativeMethods.GetWindowLongPtr(_cachedHwnd, NativeMethods.GWL_EXSTYLE);
                    NativeMethods.SetWindowLongPtr(_cachedHwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle.ToInt64() | NativeMethods.WS_EX_TOOLWINDOW));
                }
                PinToDesktop();
            }
        }

        public static readonly DependencyProperty GlassOpacityProperty =
            DependencyProperty.Register("GlassOpacity", typeof(double), typeof(MainWindow),
            new PropertyMetadata(1.0, OnGlassOpacityChanged));

        public double GlassOpacity
        {
            get { return (double)GetValue(GlassOpacityProperty); }
            set { SetValue(GlassOpacityProperty, value); }
        }

        private static void OnGlassOpacityChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is MainWindow window)
            {
                IntPtr hwnd = window._cachedHwnd != IntPtr.Zero
                    ? window._cachedHwnd
                    : new WindowInteropHelper(window).Handle;
                ApplyAcrylicToHwnd(hwnd, window._currentFenceColor, window._currentOpacity * (double)e.NewValue);
            }
        }

        public void SetFenceColor(Color color, double opacity)
        {
            _currentFenceColor = color; _currentOpacity = opacity;
            _autoMatchColor = false;
            _colorSource = FenceColorSource.Custom;
            ApplyAcrylicBlur(color, opacity);
            SaveFenceState();
        }

        public void SetFenceOpacity(double opacity)
        {
            _currentOpacity = opacity;
            ApplyAcrylicBlur(_currentFenceColor, _currentOpacity);
            SaveFenceState();
        }

        public void UseThemeColor()
        {
            _autoMatchColor = false;
            _colorSource = FenceColorSource.Theme;
            if (Application.Current?.TryFindResource("CustomBackgroundColor") is Color themeBg && themeBg.A > 0)
            {
                _currentOpacity = themeBg.A / 255.0;
            }
            else
            {
                _currentOpacity = 0.75;
            }
            ResolveBodyColor();
            SaveFenceState();
        }
        public void DashboardSaveAndRefresh() { ApplySorting(); SaveFenceState(); AnimateGhostMode(false); }
        public void UpdateGlobalGhostMode(bool isEnabled) { _globalGhostMode = isEnabled; AnimateGhostMode(false); }
        public void UpdateRestoreFilesOnDelete(bool isEnabled) { _restoreFilesOnDelete = isEnabled; }

        public void UpdateLockState(bool isLocked)
        {
            _isLocked = isLocked;

            if (isLocked && _isManualDragging)
            {
                _isManualDragging = false;
                _hoveredTargetFence?.SetMergeHighlight(false);
                _hoveredTargetFence = null;
                try { HeaderBorder.ReleaseMouseCapture(); } catch { }
            }

            if (HeaderBorder is not null)
            {
                HeaderBorder.Cursor = isLocked ? Cursors.Arrow : Cursors.Hand;
            }

            if (ResizeHandlesHost is not null)
            {
                ResizeHandlesHost.Visibility = isLocked ? Visibility.Collapsed : Visibility.Visible;
            }

            if (MenuLockFences is not null)
            {
                MenuLockFences.IsChecked = isLocked;
            }
        }

        public void UpdateSearchVisibility()
        {
            if (SearchIcon is not null) SearchIcon.Visibility = ShowSearch ? Visibility.Visible : Visibility.Collapsed;
            if (SearchBox is not null) { SearchBox.Visibility = Visibility.Collapsed; SearchBox.Text = string.Empty; }
            UpdateTitleAlignmentLayout();
        }

        private void HeaderGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.WidthChanged)
            {
                UpdateTitleAlignmentLayout();
            }
        }

        public void UpdateTitleAlignmentLayout()
        {
            if (TitleStack is null || TitleText is null) return;
            double headerWidth = HeaderGrid is not null && HeaderGrid.ActualWidth > 0
                ? HeaderGrid.ActualWidth
                : this.ActualWidth;
            var layout = Core.FenceTitleLayout.Compute(_titleAlignment, ShowSearch, headerWidth);
            TitleStack.HorizontalAlignment = layout.HorizontalAlignment;
            TitleStack.Margin = layout.Margin;
            TitleText.HorizontalAlignment = layout.HorizontalAlignment;
            TitleText.TextAlignment = layout.TextAlignment;
        }

        public void DashboardDelete()
        {
            _saveTimer.Stop();
            _isDeleted = true;
            IsPendingDeletion = true;
            ProcessVaultOnDeletion();
            try
            {
                if (_saveGate.Wait(2000))
                {
                    try
                    {
                        if (File.Exists(_saveFilePath)) File.Delete(_saveFilePath);
                    }
                    finally
                    {
                        _saveGate.Release();
                    }
                }
                else if (File.Exists(_saveFilePath))
                {
                    File.Delete(_saveFilePath);
                }
            }
            catch (ObjectDisposedException)
            {
                try { if (File.Exists(_saveFilePath)) File.Delete(_saveFilePath); } catch (Exception ex) { LogError("DashboardDelete", ex); }
            }
            catch (Exception ex) { LogError("DashboardDelete", ex); }
            this.Close();
        }

        public void RestoreSnapshot(SnapshotData snap)
        {
            this.BeginAnimation(Window.LeftProperty, null);
            this.BeginAnimation(Window.TopProperty, null);
            this.BeginAnimation(Window.WidthProperty, null);
            this.BeginAnimation(Window.HeightProperty, null);

            _isRolledUp = snap.IsRolledUp;
            _isTemporarilyRevealed = false;

            this.Left = snap.Left;
            this.Top = snap.Top;
            this.Width = snap.Width;
            this.Height = snap.Height;

            _expandedLeft = double.IsFinite(snap.ExpandedLeft) ? snap.ExpandedLeft : snap.Left;
            _expandedTop = double.IsFinite(snap.ExpandedTop) ? snap.ExpandedTop : snap.Top;
            _expandedWidth = snap.ExpandedWidth > 0 ? snap.ExpandedWidth : snap.Width;
            _expandedHeight = snap.ExpandedHeight > 0 ? snap.ExpandedHeight : snap.Height;

            DetermineDockState(); UpdateDockOrientation();
            SaveFenceState();
        }

        private bool IsBoundsOnAnyScreen(double width, double height)
        {
            try
            {
                if (PresentationSource.FromVisual(this) is not null)
                {
                    Point topLeft = PointToScreen(new Point(0, 0));
                    Point bottomRight = PointToScreen(new Point(width, height));
                    var physRect = new System.Drawing.Rectangle(
                        (int)Math.Round(topLeft.X),
                        (int)Math.Round(topLeft.Y),
                        Math.Max(1, (int)Math.Round(bottomRight.X - topLeft.X)),
                        Math.Max(1, (int)Math.Round(bottomRight.Y - topLeft.Y)));

                    foreach (var screen in System.Windows.Forms.Screen.AllScreens)
                    {
                        if (screen.Bounds.IntersectsWith(physRect))
                            return true;
                    }
                    return false;
                }
            }
            catch { }

            Rect virtualScreen = new(
                SystemParameters.VirtualScreenLeft,
                SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth,
                SystemParameters.VirtualScreenHeight);
            Rect fenceBounds = new(this.Left, this.Top, width, height);
            return virtualScreen.IntersectsWith(fenceBounds);
        }

        private Rect GetCurrentScreenWorkingAreaLogical()
        {
            var helper = new WindowInteropHelper(this);
            var screen = System.Windows.Forms.Screen.FromHandle(helper.Handle);
            if (screen == null)
            {
                return new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
            }

            var workArea = screen.WorkingArea;
            try
            {
                if (PresentationSource.FromVisual(this) != null)
                {
                    var relTopLeft = PointFromScreen(new System.Windows.Point(workArea.Left, workArea.Top));
                    var relBottomRight = PointFromScreen(new System.Windows.Point(workArea.Right, workArea.Bottom));
                    double left = this.Left + relTopLeft.X;
                    double top = this.Top + relTopLeft.Y;
                    double width = relBottomRight.X - relTopLeft.X;
                    double height = relBottomRight.Y - relTopLeft.Y;
                    return new Rect(left, top, Math.Max(0, width), Math.Max(0, height));
                }
            }
            catch
            {
            }

            double dpiX = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            double dpiY = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
            return new Rect(workArea.Left / dpiX, workArea.Top / dpiY, workArea.Width / dpiX, workArea.Height / dpiY);
        }

        public void ClampToScreen()
        {
            Rect workArea = GetCurrentScreenWorkingAreaLogical();
            double logicalWidth = workArea.Width;
            double logicalHeight = workArea.Height;
            double logicalLeft = workArea.Left;
            double logicalTop = workArea.Top;
            double logicalRight = workArea.Right;
            double logicalBottom = workArea.Bottom;

            bool changed = false;

            if (_expandedWidth > logicalWidth) { _expandedWidth = logicalWidth; changed = true; }
            if (_expandedHeight > logicalHeight) { _expandedHeight = logicalHeight; changed = true; }

            if (_expandedLeft > logicalRight - 50) { _expandedLeft = logicalRight - _expandedWidth; changed = true; }
            if (_expandedTop > logicalBottom - 50) { _expandedTop = logicalBottom - _expandedHeight; changed = true; }

            if (_expandedLeft < logicalLeft) { _expandedLeft = logicalLeft; changed = true; }
            if (_expandedTop < logicalTop) { _expandedTop = logicalTop; changed = true; }

            if (changed)
            {
                if (!_isRolledUp || _isTemporarilyRevealed)
                {
                    this.Left = _expandedLeft;
                    this.Top = _expandedTop;
                    this.Width = _expandedWidth;
                    this.Height = _expandedHeight;
                }
                else
                {
                    if (_dockState == DockState.Bottom) { this.Top = _expandedTop + (_expandedHeight - HEADER_SIZE); this.Left = _expandedLeft; this.Width = _expandedWidth; this.Height = HEADER_SIZE; }
                    else if (_dockState == DockState.Right) { this.Left = _expandedLeft + (_expandedWidth - HEADER_SIZE); this.Top = _expandedTop; this.Width = HEADER_SIZE; this.Height = _expandedHeight; }
                    else if (_dockState == DockState.Left) { this.Left = _expandedLeft; this.Top = _expandedTop; this.Width = HEADER_SIZE; this.Height = _expandedHeight; }
                    else { this.Left = _expandedLeft; this.Top = _expandedTop; this.Width = _expandedWidth; this.Height = HEADER_SIZE; }
                }

                DetermineDockState();
                UpdateDockOrientation();
                SaveFenceState();
            }
        }

        private void ProcessVaultOnDeletion()
        {
            if (_isPortal) return;
            try
            {
                bool restoreFiles = _restoreFilesOnDelete;

                string storageDir = Core.Services.FenceVaultService.GetStorageDirectory(App.ConfigFolder, FenceId);

                if (Directory.Exists(storageDir))
                {
                    if (restoreFiles)
                    {
                        string desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                        _ = Core.Services.FenceVaultService.RestoreDesktopFiles(storageDir, desktopPath, out int failed);

                        try
                        {
                            if (Directory.Exists(storageDir))
                            {
                                bool empty = Directory.GetFileSystemEntries(storageDir).Length == 0;
                                if (empty)
                                {
                                    Directory.Delete(storageDir, true);
                                }
                                else
                                {
                                    LogError($"RestoreToDesktop left {failed} item(s) in the vault; recycling rather than deleting",
                                             new IOException("restore incomplete"));
                                    SendToRecycleBin(storageDir);
                                }
                            }
                        }
                        catch (Exception ex) { LogError("DisposeVaultAfterRestore", ex); }
                    }
                    else
                    {
                        SendToRecycleBin(storageDir);
                    }
                }
            }
            catch (Exception ex) { LogError("ProcessVaultOnDeletion", ex); }
        }

        private static string SanitizeFenceId(string? id) => Core.Services.FenceVaultService.SanitizeFenceId(id);
        public MainWindow()
        {
            InitializeComponent();
            FenceId = "DESIGNER";
            _saveFilePath = Path.Combine(App.ConfigFolder, "Fences", "designer.json");
            _titleAlignment = Core.FenceTitleLayout.Normalize(App.DefaultTitleAlignment);
            UpdateTitleAlignmentLayout();
            System.Windows.Automation.AutomationProperties.SetAutomationId(this, $"FenceWindow_{FenceId}");
            System.Windows.Automation.AutomationProperties.SetName(this, FenceTitle ?? "Fluid Fence");

            _saveTimer.Interval = TimeSpan.FromSeconds(1.5);
            _saveTimer.Tick += async (_, _) => { _saveTimer.Stop(); await PerformDiskWriteAsync(); };

            _portalDebounceTimer.Interval = TimeSpan.FromMilliseconds(200);
            _portalDebounceTimer.Tick += (_, _) =>
            {
                _portalDebounceTimer.Stop();
                if (_isClosing || _isDeleted || !_isPortal) return;
                _ = RefreshPortalUIAsync();
            };

            _rollUpDebounceTimer.Interval = TimeSpan.FromMilliseconds(150);
            _rollUpDebounceTimer.Tick += (_, _) => { _rollUpDebounceTimer.Stop(); HandleDebouncedRollUp(); };

            _searchDebounceTimer.Interval = TimeSpan.FromMilliseconds(100);
            _searchDebounceTimer.Tick += (_, _) => { _searchDebounceTimer.Stop(); RefreshIconUI(); };

            Core.Theming.ThemeEngine.ThemeApplied += OnThemeApplied;
        }

        private void OnThemeApplied(object? sender, Core.Theming.ThemeDefinition theme)
        {
            if (_isClosing || _isDeleted || _resourcesReleased) return;
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(() => OnThemeApplied(sender, theme));
                return;
            }
            if (_isClosing || _isDeleted || _resourcesReleased) return;
            ResolveBodyColor();
        }

        public MainWindow(string fenceId) : this()
        {
            FenceId = SanitizeFenceId(fenceId);
            _saveFilePath = Path.Combine(App.ConfigFolder, "Fences", $"{FenceId}.json");
            System.Windows.Automation.AutomationProperties.SetAutomationId(this, $"FenceWindow_{FenceId}");
        }

        private static void LogError(string context, Exception ex)
        {
            App.LogError($"Fence_{context}", ex);
        }

        public void RevealTemporarily()
        {
            if (_isRolledUp && !_isTemporarilyRevealed)
            {
                AnimateReveal();
                _isTemporarilyRevealed = true;
            }
        }

        public void DismissTemporaryReveal()
        {
            if (_isRolledUp && _isTemporarilyRevealed)
            {
                AnimateRollUp();
                _isTemporarilyRevealed = false;
            }
        }

        private void Window_Deactivated(object sender, EventArgs e)
        {
            _rollUpDebounceTimer.Stop();
            Keyboard.ClearFocus();
            FocusManager.SetFocusedElement(FocusManager.GetFocusScope(this), null);
            SearchBox.Text = ""; SearchBox.Visibility = Visibility.Collapsed;

            bool isSettingsOpen = Application.Current.Windows.OfType<SettingsWindow>().Any(w => w.IsVisible);
            if (!isSettingsOpen && _isRolledUp && _isTemporarilyRevealed)
            {
                AnimateRollUp();
                _isTemporarilyRevealed = false;
            }

            if (!this.IsMouseOver && !isSettingsOpen)
            {
                AnimateGhostMode(false);
            }
        }

        private void Window_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (Keyboard.FocusedElement is TextBox textBox && !textBox.IsMouseOver)
            {
                this.Focus();
            }
        }

        private static unsafe void ApplyAcrylicToHwnd(IntPtr hwnd, Color color, double opacity)
        {
            if (hwnd == IntPtr.Zero) return;
            NativeMethods.AccentPolicy accent;
            if (opacity <= 0.02)
            {
                accent = new NativeMethods.AccentPolicy
                {
                    AccentState = NativeMethods.AccentState.ACCENT_DISABLED,
                    GradientColor = 0
                };
            }
            else
            {
                byte a = (byte)Math.Clamp(opacity * 255, 1, 255);
                // WCA_ACCENT_POLICY expects AABBGGRR byte order rather than ARGB.
                uint gradientColor = (uint)((a << 24) | (color.B << 16) | (color.G << 8) | color.R);
                accent = new NativeMethods.AccentPolicy
                {
                    AccentState = NativeMethods.AccentState.ACCENT_ENABLE_ACRYLICBLURBEHIND,
                    GradientColor = gradientColor
                };
            }
            var data = new NativeMethods.WindowCompositionAttributeData
            {
                Attribute = NativeMethods.WindowCompositionAttribute.WCA_ACCENT_POLICY,
                SizeOfData = (nuint)sizeof(NativeMethods.AccentPolicy),
                Data = (nint)(&accent)
            };
            NativeMethods.SetWindowCompositionAttribute(hwnd, ref data);
        }

        private static void ApplyRoundedWindowCorners(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            int cornerPreference = (int)NativeMethods.DWM_WINDOW_CORNER_PREFERENCE.DWMWCP_ROUND;
            NativeMethods.DwmSetWindowAttribute(hwnd, (int)NativeMethods.DWMWINDOWATTRIBUTE.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPreference, sizeof(int));
        }

        private void ShowUnreadableState()
        {
            try
            {
                if (TitleText is not null) TitleText.Text = "Fence data unreadable";

                if (IconPanel is not null)
                {
                    IconPanel.Children.Clear();
                    var message = new TextBlock
                    {
                        Text = "This fence's saved data could not be read, so nothing is being " +
                               "loaded or saved. The file has been left untouched:\n\n" +
                               _saveFilePath +
                               "\n\nRestore it from a backup, or delete this fence to start over.",
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(12),
                        MaxWidth = 320
                    };
                    message.SetResourceReference(TextBlock.ForegroundProperty, "CustomTextPrimaryBrush");
                    IconPanel.Children.Add(message);
                }
            }
            catch (Exception ex) { LogError("ShowUnreadableState", ex); }
        }

        private void ResolveBodyColor()
        {
            try
            {
                switch (_colorSource)
                {
                    case FenceColorSource.Custom:
                        break;

                    case FenceColorSource.AutoMatch:
                        if (ThemeUtility.TryGetCachedWallpaperColor(out Color cachedColor))
                        {
                            _currentFenceColor = cachedColor;
                        }
                        else
                        {
                            _ = Task.Run(() => ThemeUtility.GetDominantWallpaperColor()).ContinueWith(t =>
                            {
                                if (t.IsCompletedSuccessfully)
                                {
                                    Dispatcher.BeginInvoke(() =>
                                    {
                                        if (!_isClosing && !_isDeleted && !_resourcesReleased && _colorSource == FenceColorSource.AutoMatch)
                                        {
                                            _currentFenceColor = t.Result;
                                            ApplyAcrylicBlur(_currentFenceColor, _currentOpacity);
                                        }
                                    });
                                }
                            }, TaskScheduler.Default);
                        }
                        break;

                    default:
                        if (Application.Current?.TryFindResource("CustomBackgroundColor") is Color themeBg)
                        {
                            _currentFenceColor = Color.FromRgb(themeBg.R, themeBg.G, themeBg.B);
                        }
                        break;
                }

                ApplyAcrylicBlur(_currentFenceColor, _currentOpacity);
            }
            catch (Exception ex) { LogError("ResolveBodyColor", ex); }
        }

        private void ApplyAcrylicBlur(Color color, double opacity)
        {
            _currentFenceColor = color; _currentOpacity = opacity;
            var windowHelper = new WindowInteropHelper(this);
            if (windowHelper.Handle != IntPtr.Zero)
            {
                ApplyAcrylicToHwnd(windowHelper.Handle, color, opacity * GlassOpacity);
            }

            UpdateFenceSurfaceVisuals();
        }

        private static BitmapImage? LoadFrozenArtwork(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || Core.Services.ShellLinkParser.IsUncPath(path) || !File.Exists(path))
                return null;
            if (_artworkCache.TryGetValue(path, out var cached)) return cached;
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.DecodePixelWidth = 960;
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                bmp.Freeze();
                if (_artworkCache.Count < 32) _artworkCache[path] = bmp;
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        private void ApplySurfaceChrome()
        {
            if (SurfaceRimBorder is null || SurfaceTopSheen is null) return;
            if (_currentOpacity <= 0.02)
            {
                SurfaceRimBorder.Visibility = Visibility.Collapsed;
                SurfaceTopSheen.Visibility = Visibility.Collapsed;
                return;
            }

            if (!Core.Theming.ThemeEngine.TryParseColor(_currentTheme.AccentColor, out Color accent))
                accent = Color.FromRgb(0x38, 0xF2, 0xE6);
            if (!Core.Theming.ThemeEngine.TryParseColor(_currentTheme.PrimaryColor, out Color primary))
                primary = accent;

            string style = _currentTheme.SurfaceStyle ?? "";
            if (_cachedRimBrush is null ||
                _cachedSheenBrush is null ||
                !string.Equals(_cachedChromeStyle, style, StringComparison.OrdinalIgnoreCase) ||
                _cachedChromePrimary != primary ||
                _cachedChromeAccent != accent)
            {
                Color rimTopLeft;
                Color rimMid;
                Color rimBottomRight;
                Color sheenPeak;

                if (string.Equals(style, "prism", StringComparison.OrdinalIgnoreCase))
                {
                    rimTopLeft = Color.FromArgb(140, primary.R, primary.G, primary.B);
                    rimMid = Color.FromArgb(48, 255, 255, 255);
                    rimBottomRight = Color.FromArgb(115, accent.R, accent.G, accent.B);
                    sheenPeak = Color.FromArgb(170, 255, 255, 255);
                }
                else if (string.Equals(style, "lacquer", StringComparison.OrdinalIgnoreCase))
                {
                    rimTopLeft = Color.FromArgb(135, primary.R, primary.G, primary.B);
                    rimMid = Color.FromArgb(42, accent.R, accent.G, accent.B);
                    rimBottomRight = Color.FromArgb(75, primary.R, primary.G, primary.B);
                    sheenPeak = Color.FromArgb(145, primary.R, primary.G, primary.B);
                }
                else if (string.Equals(style, "porcelain", StringComparison.OrdinalIgnoreCase))
                {
                    rimTopLeft = Color.FromArgb(200, 255, 255, 255);
                    rimMid = Color.FromArgb(70, primary.R, primary.G, primary.B);
                    rimBottomRight = Color.FromArgb(95, primary.R, primary.G, primary.B);
                    sheenPeak = Color.FromArgb(220, 255, 255, 255);
                }
                else if (string.Equals(style, "obsidian", StringComparison.OrdinalIgnoreCase))
                {
                    rimTopLeft = Color.FromArgb(110, 255, 255, 255);
                    rimMid = Color.FromArgb(40, accent.R, accent.G, accent.B);
                    rimBottomRight = Color.FromArgb(80, primary.R, primary.G, primary.B);
                    sheenPeak = Color.FromArgb(135, 255, 255, 255);
                }
                else if (string.Equals(style, "liquidglass", StringComparison.OrdinalIgnoreCase))
                {
                    rimTopLeft = Color.FromArgb(160, 255, 255, 255);
                    rimMid = Color.FromArgb(55, primary.R, primary.G, primary.B);
                    rimBottomRight = Color.FromArgb(110, accent.R, accent.G, accent.B);
                    sheenPeak = Color.FromArgb(190, 255, 255, 255);
                }
                else
                {
                    rimTopLeft = Color.FromArgb(85, 255, 255, 255);
                    rimMid = Color.FromArgb(24, 255, 255, 255);
                    rimBottomRight = Color.FromArgb(50, accent.R, accent.G, accent.B);
                    sheenPeak = Color.FromArgb(110, 255, 255, 255);
                }

                var rimBrush = new LinearGradientBrush
                {
                    StartPoint = new System.Windows.Point(0, 0),
                    EndPoint = new System.Windows.Point(1, 1)
                };
                rimBrush.GradientStops.Add(new GradientStop(rimTopLeft, 0.0));
                rimBrush.GradientStops.Add(new GradientStop(rimMid, 0.5));
                rimBrush.GradientStops.Add(new GradientStop(rimBottomRight, 1.0));
                rimBrush.Freeze();

                var sheenBrush = new LinearGradientBrush
                {
                    StartPoint = new System.Windows.Point(0, 0.5),
                    EndPoint = new System.Windows.Point(1, 0.5)
                };
                sheenBrush.GradientStops.Add(new GradientStop(Colors.Transparent, 0.0));
                sheenBrush.GradientStops.Add(new GradientStop(sheenPeak, 0.5));
                sheenBrush.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));
                sheenBrush.Freeze();

                _cachedChromeStyle = style;
                _cachedChromePrimary = primary;
                _cachedChromeAccent = accent;
                _cachedRimBrush = rimBrush;
                _cachedSheenBrush = sheenBrush;
            }

            SurfaceRimBorder.BorderBrush = _cachedRimBrush;
            SurfaceRimBorder.Visibility = Visibility.Visible;
            SurfaceTopSheen.Background = _cachedSheenBrush;
            SurfaceTopSheen.Visibility = Visibility.Visible;
        }

        private void ClearBackgroundArtwork()
        {
            if (BackgroundArtwork is null) return;
            BackgroundArtwork.Visibility = Visibility.Collapsed;
            BackgroundArtwork.OpacityMask = null;
            BackgroundArtwork.Source = null;
        }

        private void SyncMediaHostVisibility()
        {
            if (BackgroundMediaHost is null) return;
            bool anyVisible = (BackgroundArtwork is not null && BackgroundArtwork.Visibility == Visibility.Visible) ||
                              (BackgroundMedia is not null && BackgroundMedia.Visibility == Visibility.Visible);
            BackgroundMediaHost.Visibility = anyVisible ? Visibility.Visible : Visibility.Collapsed;
        }

        private Brush? GetCachedFeatherMask(Core.Theming.MediaFeatherMode mode, double fraction)
        {
            int key = (int)Math.Round(fraction * 200.0);
            if (mode == Core.Theming.MediaFeatherMode.None || key <= 0)
                return null;

            if (mode != _cachedFeatherMode || key != _cachedFeatherKey)
            {
                _cachedFeatherBrush = Core.Theming.BackgroundMediaLayout.CreateFeatherMask(mode, key / 200.0);
                _cachedFeatherMode = mode;
                _cachedFeatherKey = key;
            }

            return _cachedFeatherBrush;
        }

        private void ApplyMediaPlacement(FrameworkElement element, double mediaWidth, double mediaHeight, Core.Theming.MediaHorizontalAnchor anchor)
        {
            if (BackgroundMediaHost is null) return;
            double hostW = BackgroundMediaHost.ActualWidth > 0 ? BackgroundMediaHost.ActualWidth : MainGrid.ActualWidth;
            double hostH = BackgroundMediaHost.ActualHeight > 0 ? BackgroundMediaHost.ActualHeight : MainGrid.ActualHeight;
            if (hostW <= 0 || hostH <= 0) return;

            double insetTop = (_dockState == DockState.Top || _dockState == DockState.Floating) ? HEADER_SIZE : 0;
            double insetBottom = _dockState == DockState.Bottom ? HEADER_SIZE : 0;
            double insetLeft = _dockState == DockState.Left ? HEADER_SIZE : 0;
            double insetRight = _dockState == DockState.Right ? HEADER_SIZE : 0;

            var placement = Core.Theming.BackgroundMediaLayout.Compute(
                hostW,
                hostH,
                insetTop,
                insetBottom,
                insetLeft,
                insetRight,
                mediaWidth,
                mediaHeight,
                anchor);

            element.Margin = new Thickness(placement.Left, placement.Top, 0, 0);
            element.Width = placement.Width;
            element.Height = placement.Height;

            if (element is Image img)
                img.Stretch = placement.Stretch;
            else if (element is MediaElement media)
                media.Stretch = placement.Stretch;

            element.OpacityMask = GetCachedFeatherMask(placement.FeatherMode, placement.FeatherFraction);
        }

        private void UpdateBackgroundMediaLayout()
        {
            if (BackgroundMediaHost is null) return;

            var anchor = Core.Theming.BackgroundMediaLayout.ResolveHorizontalAnchor(
                _currentTheme.BackgroundMediaPath,
                _currentTheme.BackgroundArtworkPath);

            if (BackgroundArtwork is not null && BackgroundArtwork.Visibility == Visibility.Visible)
            {
                (double artW, double artH) = BackgroundArtwork.Source is BitmapSource bs && bs.PixelWidth > 0 && bs.PixelHeight > 0
                    ? (bs.PixelWidth, bs.PixelHeight)
                    : (_activeArtworkWidth, _activeArtworkHeight);
                ApplyMediaPlacement(BackgroundArtwork, artW, artH, anchor);
            }

            if (BackgroundMedia is not null && BackgroundMedia.Visibility == Visibility.Visible)
            {
                (double vidW, double vidH) = BackgroundMedia.NaturalVideoWidth > 0 && BackgroundMedia.NaturalVideoHeight > 0
                    ? (BackgroundMedia.NaturalVideoWidth, BackgroundMedia.NaturalVideoHeight)
                    : (_activeArtworkWidth, _activeArtworkHeight);
                ApplyMediaPlacement(BackgroundMedia, vidW, vidH, anchor);
            }
        }

        public void RefreshThemeMotion() => UpdateFenceSurfaceVisuals();

        private void StopBackgroundMedia()
        {
            _activeMediaUri = null;
            _isMediaPlaying = false;
            if (BackgroundMedia is null) return;
            try
            {
                BackgroundMedia.Visibility = Visibility.Collapsed;
                BackgroundMedia.OpacityMask = null;
                BackgroundMedia.Stop();
                BackgroundMedia.Close();
                BackgroundMedia.Source = null;
            }
            catch { }
        }

        private void BackgroundMedia_MediaOpened(object sender, RoutedEventArgs e)
        {
            if (_isClosing || _isDeleted || !App.EnableThemeMotion || BackgroundMedia is null) return;
            try
            {
                _isMediaPlaying = true;
                BackgroundMedia.Position = TimeSpan.Zero;
                BackgroundMedia.Opacity = _currentTheme.MediaOpacity * _currentOpacity;
                BackgroundMedia.Visibility = Visibility.Visible;
                if (!_isRolledUp || !App.PauseMediaOnRollup)
                {
                    BackgroundMedia.Play();
                }
                ClearBackgroundArtwork();
                SyncMediaHostVisibility();
                UpdateBackgroundMediaLayout();
            }
            catch { }
        }

        private void BackgroundMediaHost_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (BackgroundMediaClip is null) return;
            double radius = Application.Current?.TryFindResource("CustomCornerRadius") is CornerRadius cr ? cr.TopLeft : 8.0;
            BackgroundMediaClip.Rect = new Rect(0, 0, Math.Max(0, e.NewSize.Width), Math.Max(0, e.NewSize.Height));
            BackgroundMediaClip.RadiusX = radius;
            BackgroundMediaClip.RadiusY = radius;
            UpdateBackgroundMediaLayout();
        }

        private void BackgroundMedia_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
        {
            StopBackgroundMedia();
            if (BackgroundArtwork is not null)
            {
                BitmapImage? artwork = LoadFrozenArtwork(_currentTheme.BackgroundArtworkPath);
                if (artwork is not null)
                {
                    _activeArtworkWidth = artwork.PixelWidth;
                    _activeArtworkHeight = artwork.PixelHeight;
                    BackgroundArtwork.Source = artwork;
                    BackgroundArtwork.Opacity = Math.Clamp(_currentTheme.MediaOpacity * _currentOpacity * 0.94, 0.0, 1.0);
                    BackgroundArtwork.Visibility = Visibility.Visible;
                }
            }
            SyncMediaHostVisibility();
            UpdateBackgroundMediaLayout();
        }

        private void UpdateFenceSurfaceVisuals()
        {
            try
            {
                bool isBlendedIntoWallpaper = _currentOpacity <= 0.02;
                if (isBlendedIntoWallpaper)
                {
                    MainBorder.Background = _hitTestBackgroundBrush;
                    if (HeaderBorder is not null) HeaderBorder.Background = Brushes.Transparent;
                    ClearBackgroundArtwork();
                    StopBackgroundMedia();
                    SyncMediaHostVisibility();
                    ApplySurfaceChrome();
                    return;
                }

                bool hasFenceSpecificColor = _colorSource == FenceColorSource.AutoMatch
                                          || _colorSource == FenceColorSource.Custom;
                if (hasFenceSpecificColor)
                {
                    byte bodyAlpha = (byte)Math.Clamp(_currentOpacity * 195, 10, 235);
                    MainBorder.Background = CreateFrozenBrush(Color.FromArgb(bodyAlpha, _currentFenceColor.R, _currentFenceColor.G, _currentFenceColor.B));

                    if (HeaderBorder is not null)
                    {
                        byte headerAlpha = (byte)Math.Clamp(Math.Max(_currentOpacity, 0.35) * 235, 50, 245);
                        HeaderBorder.Background = CreateFrozenBrush(Color.FromArgb(
                            headerAlpha,
                            (byte)(_currentFenceColor.R * 0.72),
                            (byte)(_currentFenceColor.G * 0.72),
                            (byte)(_currentFenceColor.B * 0.72)));
                        HeaderBorder.Opacity = 1.0;
                    }

                    ClearBackgroundArtwork();
                    StopBackgroundMedia();
                    SyncMediaHostVisibility();
                    ApplySurfaceChrome();
                    return;
                }

                byte themeBodyAlpha = (byte)Math.Clamp(_currentOpacity * 200, 0, 255);
                MainBorder.Background = CreateFrozenBrush(Color.FromArgb(themeBodyAlpha, _currentFenceColor.R, _currentFenceColor.G, _currentFenceColor.B));

                if (HeaderBorder is not null)
                {
                    HeaderBorder.SetResourceReference(Border.BackgroundProperty, "CustomHeaderBrush");
                    HeaderBorder.Opacity = Math.Clamp(0.15 + (_currentOpacity * 0.85), 0.15, 1.0);
                }

                bool hasVideo = BackgroundMedia is not null &&
                                App.EnableThemeMotion &&
                                !string.IsNullOrWhiteSpace(_currentTheme.BackgroundMediaPath) &&
                                !Core.Services.ShellLinkParser.IsUncPath(_currentTheme.BackgroundMediaPath) &&
                                File.Exists(_currentTheme.BackgroundMediaPath);

                BitmapImage? artwork = LoadFrozenArtwork(_currentTheme.BackgroundArtworkPath);
                if (artwork is not null)
                {
                    _activeArtworkWidth = artwork.PixelWidth;
                    _activeArtworkHeight = artwork.PixelHeight;
                }
                else
                {
                    _activeArtworkWidth = 0;
                    _activeArtworkHeight = 0;
                }

                if (hasVideo && BackgroundMedia is not null)
                {
                    Uri targetUri = new(_currentTheme.BackgroundMediaPath);
                    if (_activeMediaUri != targetUri)
                    {
                        if (BackgroundArtwork is not null && artwork is not null)
                        {
                            BackgroundArtwork.Source = artwork;
                            BackgroundArtwork.Opacity = Math.Clamp(_currentTheme.MediaOpacity * _currentOpacity * 0.94, 0.0, 1.0);
                            BackgroundArtwork.Visibility = Visibility.Visible;
                        }
                        else
                        {
                            ClearBackgroundArtwork();
                        }

                        BackgroundMedia.Stop();
                        BackgroundMedia.Close();
                        _activeMediaUri = targetUri;
                        _isMediaPlaying = false;
                        BackgroundMedia.Source = targetUri;
                        BackgroundMedia.Position = TimeSpan.Zero;
                    }
                    else if (_isMediaPlaying)
                    {
                        ClearBackgroundArtwork();
                    }

                    BackgroundMedia.Opacity = _currentTheme.MediaOpacity * _currentOpacity;
                    BackgroundMedia.Visibility = Visibility.Visible;
                    if (!_isRolledUp || !App.PauseMediaOnRollup)
                    {
                        BackgroundMedia.Play();
                    }
                }
                else
                {
                    StopBackgroundMedia();
                    if (BackgroundArtwork is not null)
                    {
                        if (artwork is not null)
                        {
                            BackgroundArtwork.Source = artwork;
                            BackgroundArtwork.Opacity = Math.Clamp(_currentTheme.MediaOpacity * _currentOpacity * 0.94, 0.0, 1.0);
                            BackgroundArtwork.Visibility = Visibility.Visible;
                        }
                        else
                        {
                            ClearBackgroundArtwork();
                        }
                    }
                }

                SyncMediaHostVisibility();
                UpdateBackgroundMediaLayout();
                ApplySurfaceChrome();
            }
            catch (Exception ex) { LogError("UpdateFenceSurfaceVisuals", ex); }
        }


        public void SetInitialTab(FenceTab tab)
        {
            _tabs.Clear();
            _tabs.Add(tab);
            _activeTabIndex = 0;
            _hasInjectedTab = true;
        }

        private async Task LoadFenceStateAsync()
        {
            if (_hasInjectedTab)
            {
                RefreshTabsUI();
                SaveFenceState();
                return;
            }

            if (File.Exists(_saveFilePath))
            {
                try
                {
                    string json = await File.ReadAllTextAsync(_saveFilePath);
                    if (JsonSerializer.Deserialize(json, Core.AppJsonReadContext.Default.FenceData) is FenceData data)
                    {
                        bool wasHorizontallyRolledUp = data.IsRolledUp && double.IsFinite(data.Width) && data.Width > 0 && data.Width <= 40;
                        data.Left = double.IsFinite(data.Left) ? data.Left : 100;
                        data.Top = double.IsFinite(data.Top) ? data.Top : 100;
                        data.Width = double.IsFinite(data.Width) && data.Width >= 100 ? data.Width : (wasHorizontallyRolledUp ? HEADER_SIZE : 250);
                        data.Height = double.IsFinite(data.Height) && data.Height >= HEADER_SIZE ? data.Height : 300;
                        data.ExpandedWidth = double.IsFinite(data.ExpandedWidth) && data.ExpandedWidth >= 100 ? data.ExpandedWidth : (data.Width >= 100 ? data.Width : 250);
                        data.ExpandedHeight = double.IsFinite(data.ExpandedHeight) && data.ExpandedHeight >= HEADER_SIZE ? data.ExpandedHeight : Math.Max(data.Height, 300);
                        data.ExpandedLeft = double.IsFinite(data.ExpandedLeft) ? data.ExpandedLeft : data.Left;
                        data.ExpandedTop = double.IsFinite(data.ExpandedTop) ? data.ExpandedTop : data.Top;
                        data.Opacity = Math.Clamp(double.IsFinite(data.Opacity) ? data.Opacity : 0.7, 0.0, 1.0);
                        data.IconSize = Math.Clamp(double.IsFinite(data.IconSize) ? data.IconSize : 48, 16, 256);

                        this.Left = data.Left; this.Top = data.Top;
                        bool isOnScreen = IsBoundsOnAnyScreen(data.Width, data.Height);
                        if (!isOnScreen) { this.Left = 100; this.Top = 100; }

                        _isRolledUp = data.IsRolledUp;
                        _expandedHeight = data.ExpandedHeight; _expandedWidth = data.ExpandedWidth;
                        _expandedLeft = data.ExpandedLeft; _expandedTop = data.ExpandedTop;
                        if (!isOnScreen) { _expandedLeft = 100; _expandedTop = 100; }
                        TitleText.Text = data.Title;
                        System.Windows.Automation.AutomationProperties.SetName(this, TitleText.Text ?? string.Empty);
                        _titleAlignment = Core.FenceTitleLayout.Normalize(data.TitleAlignment);

                        ShowSearch = data.ShowSearch;
                        if (SearchIcon is not null) SearchIcon.Visibility = data.ShowSearch ? Visibility.Visible : Visibility.Collapsed;
                        if (SearchBox is not null) SearchBox.Visibility = Visibility.Collapsed;
                        UpdateTitleAlignmentLayout();

                        CurrentIconSize = data.IconSize;
                        _autoMatchColor = data.AutoMatchColor; _ghostModeOverride = data.GhostModeOverride;

                        try { _currentFenceColor = (Color)ColorConverter.ConvertFromString(data.HexColor); } catch { }
                        _currentOpacity = data.Opacity;

                        _colorSource = data.ColorSource ?? (data.AutoMatchColor
                            ? FenceColorSource.AutoMatch
                            : FenceColorSource.Theme);

                        if (_isRolledUp) { if (wasHorizontallyRolledUp) { this.Width = HEADER_SIZE; this.Height = data.Height; } else { this.Height = HEADER_SIZE; this.Width = data.Width; } }
                        else { this.Height = data.Height; this.Width = data.Width; }

                        _tabs = data.Tabs;
                        _activeTabIndex = data.ActiveTabIndex;

                        if (_tabs.Count == 0 && data.Files.Count > 0)
                        {
                            var legacyTab = new FenceTab { Title = data.Title, Files = data.Files, SortMethod = data.SortMethod, AutoSortExtensions = data.AutoSortExtensions, IsPortal = data.IsPortal, PortalPath = data.PortalPath };
                            _tabs.Add(legacyTab);
                        }

                        if (_tabs.Count == 0) _tabs.Add(new FenceTab { Title = "Main" });
                        if (_activeTabIndex >= _tabs.Count || _activeTabIndex < 0) _activeTabIndex = 0;

                        RefreshTabsUI();
                        DetermineDockState(); UpdateDockOrientation();
                    }
                }
                catch (Exception ex)
                {
                    LogError("LoadFenceStateAsync", ex);
                    _loadFailed = true;
                    ShowUnreadableState();
                }
            }
            else if (_tabs.Count == 0)
            {
                _tabs.Add(new FenceTab { Title = "Main" });
                RefreshTabsUI();
            }
        }

        private void SaveFenceState() { _saveTimer.Stop(); _saveTimer.Start(); }

        public async Task FlushPendingSaveAsync()
        {
            if (!_saveTimer.IsEnabled) return;
            _saveTimer.Stop();
            if (_isDeleted || _loadFailed) return;
            await PerformDiskWriteAsync();
        }

        private void PerformDiskWriteSynchronous()
        {
            if (_isDeleted || _loadFailed || TitleText is null) return;
            try
            {
                if (!_saveGate.Wait(2000)) return;
            }
            catch (ObjectDisposedException) { return; }

            string? tempPath = null;
            try
            {
                if (_isDeleted || _loadFailed || TitleText is null) return;
                SaveCurrentTabState();
                FenceData data = BuildFenceDataSnapshot();

                tempPath = $"{_saveFilePath}.{Guid.NewGuid():N}.tmp";
                string saveDir = Path.GetDirectoryName(_saveFilePath)!;
                Directory.CreateDirectory(saveDir);

                File.WriteAllText(tempPath, JsonSerializer.Serialize(data, Core.AppJsonWriteContext.Default.FenceData));
                if (_isDeleted)
                {
                    try { File.Delete(tempPath); } catch { }
                    return;
                }
                File.Move(tempPath, _saveFilePath, overwrite: true);
                tempPath = null;
            }
            catch (Exception ex)
            {
                if (tempPath is not null) { try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { } }
                LogError("PerformDiskWriteSynchronous", ex);
            }
            finally
            {
                try { _saveGate.Release(); } catch (ObjectDisposedException) { }
            }
        }

        private async Task PerformDiskWriteAsync()
        {
            if (_isDeleted || _loadFailed || TitleText is null) return;
            try
            {
                await _saveGate.WaitAsync();
            }
            catch (ObjectDisposedException) { return; }

            string? tempPath = null;
            try
            {
                if (_isDeleted || _loadFailed || TitleText is null) return;
                SaveCurrentTabState();
                FenceData data = BuildFenceDataSnapshot();

                tempPath = $"{_saveFilePath}.{Guid.NewGuid():N}.tmp";
                string saveDir = Path.GetDirectoryName(_saveFilePath)!;
                Directory.CreateDirectory(saveDir);

                string json = JsonSerializer.Serialize(data, Core.AppJsonWriteContext.Default.FenceData);
                await File.WriteAllTextAsync(tempPath, json).ConfigureAwait(false);
                if (_isDeleted)
                {
                    try { File.Delete(tempPath); } catch { }
                    return;
                }
                File.Move(tempPath, _saveFilePath, overwrite: true);
                tempPath = null;
            }
            catch (Exception ex)
            {
                if (tempPath is not null) { try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { } }
                LogError("PerformDiskWriteAsync", ex);
            }
            finally
            {
                try { _saveGate.Release(); } catch (ObjectDisposedException) { }
            }
        }

        private FenceData BuildFenceDataSnapshot() => new()
        {
            Left = this.Left,
            Top = this.Top,
            Width = this.Width,
            Height = this.Height,
            IsRolledUp = _isRolledUp,
            ExpandedHeight = _expandedHeight,
            ExpandedWidth = _expandedWidth,
            ExpandedLeft = _expandedLeft,
            ExpandedTop = _expandedTop,
            Tabs = _tabs,
            ActiveTabIndex = _activeTabIndex,
            Title = TitleText.Text,
            TitleAlignment = _titleAlignment,
            HexColor = $"#{_currentFenceColor.R:X2}{_currentFenceColor.G:X2}{_currentFenceColor.B:X2}",
            Opacity = _currentOpacity,
            IconSize = CurrentIconSize,
            ShowSearch = ShowSearch,
            AutoMatchColor = _autoMatchColor,
            ColorSource = _colorSource,
            GhostModeOverride = _ghostModeOverride
        };

        private void DetermineDockState()
        {
            Rect workArea = GetCurrentScreenWorkingAreaLogical();
            double thresh = 30.0;
            double dLeft = Math.Abs(this.Left - workArea.Left);
            double dRight = Math.Abs((this.Left + this.Width) - workArea.Right);
            double dTop = Math.Abs(this.Top - workArea.Top);
            double dBottom = Math.Abs((this.Top + this.Height) - workArea.Bottom);
            double minH = Math.Min(dLeft, dRight);
            double minV = Math.Min(dTop, dBottom);

            if (minH >= thresh && minV >= thresh) _dockState = DockState.Floating;
            else if (minH < thresh && minV < thresh)
            {
                if (_dockState == DockState.Left || _dockState == DockState.Right) _dockState = dRight < dLeft ? DockState.Right : DockState.Left;
                else if (_dockState == DockState.Top || _dockState == DockState.Bottom) _dockState = dBottom < dTop ? DockState.Bottom : DockState.Top;
                else _dockState = this.Width > this.Height ? (dBottom <= dTop ? DockState.Bottom : DockState.Top) : (dRight <= dLeft ? DockState.Right : DockState.Left);
            }
            else if (minV < minH) _dockState = dBottom < dTop ? DockState.Bottom : DockState.Top;
            else if (minH < minV) _dockState = dRight < dLeft ? DockState.Right : DockState.Left;
            else _dockState = this.Width > this.Height ? (dBottom <= dTop ? DockState.Bottom : DockState.Top) : (dRight <= dLeft ? DockState.Right : DockState.Left);
        }

        private void UpdateDockOrientation()
        {
            double cr = Application.Current?.TryFindResource("CustomCornerRadius") is CornerRadius c ? c.TopLeft : 8.0;
            if (_dockState == DockState.Left)
            {
                HeaderRowTop.Height = new GridLength(0); HeaderRowBottom.Height = new GridLength(0);
                HeaderColLeft.Width = new GridLength(HEADER_SIZE); HeaderColRight.Width = new GridLength(0);
                Grid.SetRow(HeaderBorder, 0); Grid.SetRowSpan(HeaderBorder, 3); Grid.SetColumn(HeaderBorder, 0); Grid.SetColumnSpan(HeaderBorder, 1);
                HeaderGrid.LayoutTransform = _rotateLeft; HeaderBorder.CornerRadius = new CornerRadius(cr, 0, 0, cr);
                if (SearchBox is not null) { Grid.SetRow(SearchBox, 0); Grid.SetRowSpan(SearchBox, 3); Grid.SetColumn(SearchBox, 0); Grid.SetColumnSpan(SearchBox, 1); SearchBox.LayoutTransform = _rotateLeft; SearchBox.HorizontalAlignment = HorizontalAlignment.Center; SearchBox.VerticalAlignment = VerticalAlignment.Center; SearchBox.Margin = new Thickness(0); SearchBox.Width = 140; }
            }
            else if (_dockState == DockState.Right)
            {
                HeaderRowTop.Height = new GridLength(0); HeaderRowBottom.Height = new GridLength(0);
                HeaderColLeft.Width = new GridLength(0); HeaderColRight.Width = new GridLength(HEADER_SIZE);
                Grid.SetRow(HeaderBorder, 0); Grid.SetRowSpan(HeaderBorder, 3); Grid.SetColumn(HeaderBorder, 2); Grid.SetColumnSpan(HeaderBorder, 1);
                HeaderGrid.LayoutTransform = _rotateRight; HeaderBorder.CornerRadius = new CornerRadius(0, cr, cr, 0);
                if (SearchBox is not null) { Grid.SetRow(SearchBox, 0); Grid.SetRowSpan(SearchBox, 3); Grid.SetColumn(SearchBox, 2); Grid.SetColumnSpan(SearchBox, 1); SearchBox.LayoutTransform = _rotateRight; SearchBox.HorizontalAlignment = HorizontalAlignment.Center; SearchBox.VerticalAlignment = VerticalAlignment.Center; SearchBox.Margin = new Thickness(0); SearchBox.Width = 140; }
            }
            else if (_dockState == DockState.Bottom)
            {
                HeaderRowTop.Height = new GridLength(0); HeaderRowBottom.Height = new GridLength(HEADER_SIZE);
                HeaderColLeft.Width = new GridLength(0); HeaderColRight.Width = new GridLength(0);
                Grid.SetRow(HeaderBorder, 2); Grid.SetRowSpan(HeaderBorder, 1); Grid.SetColumn(HeaderBorder, 0); Grid.SetColumnSpan(HeaderBorder, 3);
                HeaderGrid.LayoutTransform = Transform.Identity; HeaderBorder.CornerRadius = new CornerRadius(0, 0, cr, cr);
                if (SearchBox is not null) { Grid.SetRow(SearchBox, 2); Grid.SetRowSpan(SearchBox, 1); Grid.SetColumn(SearchBox, 0); Grid.SetColumnSpan(SearchBox, 3); SearchBox.LayoutTransform = Transform.Identity; SearchBox.HorizontalAlignment = HorizontalAlignment.Right; SearchBox.VerticalAlignment = VerticalAlignment.Bottom; SearchBox.Margin = new Thickness(0, 0, 35, 4); SearchBox.Width = 160; }
            }
            else
            {
                HeaderRowTop.Height = new GridLength(HEADER_SIZE); HeaderRowBottom.Height = new GridLength(0);
                HeaderColLeft.Width = new GridLength(0); HeaderColRight.Width = new GridLength(0);
                Grid.SetRow(HeaderBorder, 0); Grid.SetRowSpan(HeaderBorder, 1); Grid.SetColumn(HeaderBorder, 0); Grid.SetColumnSpan(HeaderBorder, 3);
                HeaderGrid.LayoutTransform = Transform.Identity; HeaderBorder.CornerRadius = new CornerRadius(cr, cr, 0, 0);
                if (SearchBox is not null) { Grid.SetRow(SearchBox, 0); Grid.SetRowSpan(SearchBox, 1); Grid.SetColumn(SearchBox, 0); Grid.SetColumnSpan(SearchBox, 3); SearchBox.LayoutTransform = Transform.Identity; SearchBox.HorizontalAlignment = HorizontalAlignment.Right; SearchBox.VerticalAlignment = VerticalAlignment.Top; SearchBox.Margin = new Thickness(0, 4, 35, 0); SearchBox.Width = 160; }
            }
            UpdateBackgroundMediaLayout();
        }

        private void AnimateGhostMode(bool isHovering)
        {
            bool useGhost = _globalGhostMode;
            if (_ghostModeOverride == 1) useGhost = true;
            if (_ghostModeOverride == 2) useGhost = false;

            if (!useGhost)
            {
                _ghostTargetHover = null;
                if (MainGrid.Opacity < 1.0) { MainGrid.BeginAnimation(OpacityProperty, null); this.BeginAnimation(GlassOpacityProperty, null); MainGrid.Opacity = 1.0; GlassOpacity = 1.0; }
                return;
            }

            if (_ghostTargetHover == isHovering) return;
            _ghostTargetHover = isHovering;

            double targetOpacity = isHovering ? 1.0 : 0.01;
            double targetGlass = isHovering ? 1.0 : 0.0;
            TimeSpan dur = Core.Theming.ThemeEngine.ScaleDuration(250);
            DoubleAnimation animOpacity = new() { To = targetOpacity, Duration = dur };
            DoubleAnimation animGlass = new() { To = targetGlass, Duration = dur };
            MainGrid.BeginAnimation(OpacityProperty, animOpacity); this.BeginAnimation(GlassOpacityProperty, animGlass);
        }

        private void AnimateRollUp()
        {
            if (BackgroundMedia.Visibility == Visibility.Visible && App.PauseMediaOnRollup) BackgroundMedia.Pause();
            TimeSpan dur = _currentTheme.RollUpAnimation == Core.AnimationStyle.None
                ? TimeSpan.Zero
                : Core.Theming.ThemeEngine.ScaleDuration(250);

            IEasingFunction? ease = _currentTheme.RollUpAnimation switch
            {
                Core.AnimationStyle.Bounce => _easeOutBounce,
                Core.AnimationStyle.Linear or Core.AnimationStyle.None => null,
                _ => _easeInOutQuart
            };

            if (_dockState == DockState.Left) { this.BeginAnimation(Window.WidthProperty, new DoubleAnimation { To = HEADER_SIZE, Duration = dur, EasingFunction = ease }); }
            else if (_dockState == DockState.Right) { this.BeginAnimation(Window.WidthProperty, new DoubleAnimation { To = HEADER_SIZE, Duration = dur, EasingFunction = ease }); this.BeginAnimation(Window.LeftProperty, new DoubleAnimation { To = _expandedLeft + (_expandedWidth - HEADER_SIZE), Duration = dur, EasingFunction = ease }); }
            else if (_dockState == DockState.Bottom) { this.BeginAnimation(Window.HeightProperty, new DoubleAnimation { To = HEADER_SIZE, Duration = dur, EasingFunction = ease }); this.BeginAnimation(Window.TopProperty, new DoubleAnimation { To = _expandedTop + (_expandedHeight - HEADER_SIZE), Duration = dur, EasingFunction = ease }); }
            else { this.BeginAnimation(Window.HeightProperty, new DoubleAnimation { To = HEADER_SIZE, Duration = dur, EasingFunction = ease }); }
        }

        private void AnimateReveal()
        {
            if (BackgroundMedia.Visibility == Visibility.Visible && App.PauseMediaOnRollup) BackgroundMedia.Play();
            TimeSpan dur = _currentTheme.RollUpAnimation == Core.AnimationStyle.None
                ? TimeSpan.Zero
                : Core.Theming.ThemeEngine.ScaleDuration(250);

            IEasingFunction? ease = _currentTheme.RollUpAnimation switch
            {
                Core.AnimationStyle.Bounce => _easeOutBounce,
                Core.AnimationStyle.Linear or Core.AnimationStyle.None => null,
                _ => _easeInOutQuart
            };

            if (_dockState == DockState.Left) { this.BeginAnimation(Window.WidthProperty, new DoubleAnimation { To = _expandedWidth, Duration = dur, EasingFunction = ease }); }
            else if (_dockState == DockState.Right) { this.BeginAnimation(Window.WidthProperty, new DoubleAnimation { To = _expandedWidth, Duration = dur, EasingFunction = ease }); this.BeginAnimation(Window.LeftProperty, new DoubleAnimation { To = _expandedLeft, Duration = dur, EasingFunction = ease }); }
            else if (_dockState == DockState.Bottom) { this.BeginAnimation(Window.HeightProperty, new DoubleAnimation { To = _expandedHeight, Duration = dur, EasingFunction = ease }); this.BeginAnimation(Window.TopProperty, new DoubleAnimation { To = _expandedTop, Duration = dur, EasingFunction = ease }); }
            else { this.BeginAnimation(Window.HeightProperty, new DoubleAnimation { To = _expandedHeight, Duration = dur, EasingFunction = ease }); }
        }

        public void ApplyTheme(Core.ThemeSettings theme)
        {
            _currentTheme = theme;
            if (_colorSource == FenceColorSource.Theme &&
                Core.Theming.ThemeEngine.TryParseColor(theme.BackgroundColor, out Color themeBg))
            {
                _currentFenceColor = Color.FromRgb(themeBg.R, themeBg.G, themeBg.B);
                ApplyAcrylicBlur(_currentFenceColor, _currentOpacity);
            }
            else
            {
                ResolveBodyColor();
            }
            UpdateDockOrientation();
        }

        private void BackgroundMedia_MediaEnded(object sender, RoutedEventArgs e)
        {
            if (_isClosing || _isDeleted || !App.EnableThemeMotion) return;
            try
            {
                BackgroundMedia.Position = TimeSpan.FromMilliseconds(1);
                if (!_isRolledUp || !App.PauseMediaOnRollup)
                {
                    BackgroundMedia.Play();
                }
            }
            catch { }
        }

        public void SetMergeHighlight(bool isHighlighted)
        {
            if (isHighlighted)
            {
                MainBorder.SetResourceReference(Border.BorderBrushProperty, "CustomSelectionStrokeBrush");
                MainBorder.BorderThickness = new Thickness(2);

                if (_isRolledUp && !_isTemporarilyRevealed)
                {
                    AnimateReveal();
                    _isTemporarilyRevealed = true;
                }
            }
            else
            {
                MainBorder.BorderBrush = Brushes.Transparent;
                MainBorder.BorderThickness = new Thickness(0);

                if (_isRolledUp && _isTemporarilyRevealed)
                {
                    if (!this.IsMouseOver)
                    {
                        AnimateRollUp();
                        _isTemporarilyRevealed = false;
                    }
                }
            }
        }

        public void MergeWithFence(MainWindow source)
        {
            this.SaveCurrentTabState();
            source.SaveCurrentTabState();
            foreach (var tab in source._tabs)
            {
                TransferTabFiles(tab, source.FenceId);
                this._tabs.Add(tab);
            }

            this._activeTabIndex = this._tabs.Count - 1;
            this.RefreshTabsUI();
            this.SaveFenceState();

            source._saveTimer.Stop();
            source._isDeleted = true;
            source.IsPendingDeletion = true;
            string sourceSaveFile = Path.Combine(App.ConfigFolder, "Fences", $"{source.FenceId}.json");
            try
            {
                if (source._saveGate.Wait(2000))
                {
                    try
                    {
                        if (File.Exists(sourceSaveFile)) File.Delete(sourceSaveFile);
                    }
                    finally
                    {
                        source._saveGate.Release();
                    }
                }
                else if (File.Exists(sourceSaveFile))
                {
                    File.Delete(sourceSaveFile);
                }
            }
            catch (ObjectDisposedException)
            {
                try { if (File.Exists(sourceSaveFile)) File.Delete(sourceSaveFile); } catch (Exception ex) { LogError("MergeWithFence delete", ex); }
            }
            catch (Exception ex) { LogError("MergeWithFence delete", ex); }
            source.Close();
        }

        private void Header_LostMouseCapture(object sender, MouseEventArgs e)
        {
            if (_isManualDragging)
            {
                _isManualDragging = false;
                _hoveredTargetFence?.SetMergeHighlight(false);
                _hoveredTargetFence = null;
            }
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _rollUpDebounceTimer.Stop();
            this.Focus();
            if (e.ChangedButton == MouseButton.Left)
            {
                if (e.ClickCount == 2)
                {
                    ToggleRollUp();
                    e.Handled = true;
                    return;
                }
                if (_isLocked)
                {
                    e.Handled = true;
                    return;
                }
                this.BeginAnimation(Window.LeftProperty, null); this.BeginAnimation(Window.TopProperty, null);
                this.BeginAnimation(Window.WidthProperty, null); this.BeginAnimation(Window.HeightProperty, null);
                _wasRolledUpBeforeDrag = _isRolledUp || _isTemporarilyRevealed;
                if (_wasRolledUpBeforeDrag) { this.Width = _expandedWidth; this.Height = _expandedHeight; this.Left = _expandedLeft; this.Top = _expandedTop; }
                _isRolledUp = false; _isTemporarilyRevealed = false; _isManualDragging = true;
                var cursorPos = System.Windows.Forms.Cursor.Position;
                _manualDragLastMouse = new System.Windows.Point(cursorPos.X, cursorPos.Y);
                _manualDragUnSnappedLeft = this.Left;
                _manualDragUnSnappedTop = this.Top;
                HeaderBorder.CaptureMouse();
                e.Handled = true;
            }
        }

        private void Header_MouseMove(object sender, MouseEventArgs e)
        {
            if (_isLocked) return;
            if (_isManualDragging)
            {
                var cursorPos = System.Windows.Forms.Cursor.Position;
                PresentationSource? source = PresentationSource.FromVisual(this);
                double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
                double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

                double mouseDX = (cursorPos.X - _manualDragLastMouse.X) / dpiX;
                double mouseDY = (cursorPos.Y - _manualDragLastMouse.Y) / dpiY;
                _manualDragLastMouse = new System.Windows.Point(cursorPos.X, cursorPos.Y);

                _manualDragUnSnappedLeft += mouseDX;
                _manualDragUnSnappedTop += mouseDY;

                double newLeft = _manualDragUnSnappedLeft;
                double newTop = _manualDragUnSnappedTop;

                double snapThresh = 25;
                Rect workArea = GetCurrentScreenWorkingAreaLogical();
                double? snappedLeft = null;
                double? snappedTop = null;

                if (Math.Abs(newLeft - workArea.Left) < snapThresh) snappedLeft = workArea.Left;
                else if (Math.Abs((newLeft + this.Width) - workArea.Right) < snapThresh) snappedLeft = workArea.Right - this.Width;

                if (Math.Abs(newTop - workArea.Top) < snapThresh) snappedTop = workArea.Top;
                else if (Math.Abs((newTop + this.Height) - workArea.Bottom) < snapThresh) snappedTop = workArea.Bottom - this.Height;

                this.Left = snappedLeft ?? newLeft;
                this.Top = snappedTop ?? newTop;

                DockState oldState = _dockState;
                DetermineDockState();
                if (oldState != _dockState) UpdateDockOrientation();

                Point mousePos = new(System.Windows.Forms.Cursor.Position.X, System.Windows.Forms.Cursor.Position.Y);
                MainWindow? currentTarget = null;
                foreach (Window w in Application.Current.Windows)
                {
                    if (w is MainWindow other && other != this && other.Visibility == Visibility.Visible && !other.IsPendingDeletion)
                    {
                        try
                        {
                            Point topLeft = other.PointToScreen(new Point(0, 0));
                            Point bottomRight = other.PointToScreen(new Point(other.ActualWidth, other.ActualHeight));
                            Rect bounds = new(topLeft, bottomRight);
                            if (bounds.Contains(mousePos))
                            {
                                currentTarget = other;
                                break;
                            }
                        }
                        catch { }
                    }
                }

                if (currentTarget != _hoveredTargetFence)
                {
                    _hoveredTargetFence?.SetMergeHighlight(false);
                    _hoveredTargetFence = currentTarget;
                    _hoveredTargetFence?.SetMergeHighlight(true);
                }
            }
        }

        private void Header_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_isManualDragging)
            {
                _isManualDragging = false; HeaderBorder.ReleaseMouseCapture();

                if (_hoveredTargetFence != null)
                {
                    var target = _hoveredTargetFence;
                    _hoveredTargetFence = null;

                    target.MergeWithFence(this);
                    target.SetMergeHighlight(false);
                    return;
                }

                double savedExpandedWidth = _expandedWidth; double savedExpandedHeight = _expandedHeight;
                DetermineDockState(); UpdateDockOrientation();
                _expandedWidth = savedExpandedWidth; _expandedHeight = savedExpandedHeight;

                Rect workArea = GetCurrentScreenWorkingAreaLogical();

                if (_dockState == DockState.Bottom) { _expandedTop = workArea.Bottom - _expandedHeight; _expandedLeft = this.Left; }
                else if (_dockState == DockState.Right) { _expandedLeft = workArea.Right - _expandedWidth; _expandedTop = this.Top; }
                else if (_dockState == DockState.Left) { _expandedLeft = workArea.Left; _expandedTop = this.Top; }
                else if (_dockState == DockState.Top) { _expandedTop = workArea.Top; _expandedLeft = this.Left; }
                else { _expandedLeft = this.Left; _expandedTop = this.Top; }

                if (_wasRolledUpBeforeDrag)
                {
                    _isRolledUp = true;
                    if (this.IsMouseOver)
                    {
                        _isTemporarilyRevealed = true;
                        if (_dockState == DockState.Left || _dockState == DockState.Right) this.Width = _expandedWidth;
                        else this.Height = _expandedHeight;
                        this.Left = _expandedLeft;
                        this.Top = _expandedTop;
                    }
                    else
                    {
                        _isTemporarilyRevealed = false;
                        if (_dockState == DockState.Bottom) { this.Height = HEADER_SIZE; this.Width = _expandedWidth; this.Top = _expandedTop + (_expandedHeight - HEADER_SIZE); this.Left = _expandedLeft; }
                        else if (_dockState == DockState.Right) { this.Width = HEADER_SIZE; this.Height = _expandedHeight; this.Left = _expandedLeft + (_expandedWidth - HEADER_SIZE); this.Top = _expandedTop; }
                        else if (_dockState == DockState.Left) { this.Width = HEADER_SIZE; this.Height = _expandedHeight; this.Left = _expandedLeft; this.Top = _expandedTop; }
                        else { this.Height = HEADER_SIZE; this.Width = _expandedWidth; this.Left = _expandedLeft; this.Top = _expandedTop; }
                        AnimateRollUp();
                    }
                }
                else { this.Left = _expandedLeft; this.Top = _expandedTop; }
                SaveFenceState();
                _ = App.SaveCurrentLayoutAsync();
            }
        }

        private void ToggleRollUp()
        {
            bool wasRolled = _isRolledUp || _wasRolledUpBeforeDrag;
            _isManualDragging = false;
            _wasRolledUpBeforeDrag = false;
            try { HeaderBorder.ReleaseMouseCapture(); } catch { }

            if (wasRolled)
            {
                _isRolledUp = false;
                _isTemporarilyRevealed = false;
                AnimateReveal();
            }
            else
            {
                DetermineDockState();
                UpdateDockOrientation();
                this.BeginAnimation(Window.HeightProperty, null);
                this.BeginAnimation(Window.WidthProperty, null);
                this.BeginAnimation(Window.LeftProperty, null);
                this.BeginAnimation(Window.TopProperty, null);
                _expandedHeight = this.Height;
                _expandedWidth = this.Width;
                _expandedLeft = this.Left;
                _expandedTop = this.Top;
                _isRolledUp = true;
                _isTemporarilyRevealed = false;
                AnimateRollUp();
            }
            SaveFenceState();
        }

        private void StartNativeResize(int direction)
        {
            if (_isLocked) return;
            _rollUpDebounceTimer.Stop();
            if (_isRolledUp && !_isTemporarilyRevealed) return;
            this.BeginAnimation(Window.HeightProperty, null); this.BeginAnimation(Window.WidthProperty, null); this.BeginAnimation(Window.LeftProperty, null); this.BeginAnimation(Window.TopProperty, null);

            bool wasRolledUp = _isRolledUp || _isTemporarilyRevealed;
            if (_isRolledUp || _isTemporarilyRevealed) { _isRolledUp = false; _isTemporarilyRevealed = false; }

            NativeMethods.ReleaseCapture();
            var helper = new WindowInteropHelper(this);
            NativeMethods.SendMessage(helper.Handle, NativeMethods.WM_SYSCOMMAND, (IntPtr)(NativeMethods.SC_SIZE + direction), IntPtr.Zero);

            DetermineDockState(); UpdateDockOrientation();
            _expandedLeft = this.Left; _expandedTop = this.Top; _expandedWidth = this.Width; _expandedHeight = this.Height;

            if (wasRolledUp)
            {
                _isRolledUp = true;
                _isTemporarilyRevealed = true;
                if (!this.IsMouseOver)
                {
                    _rollUpDebounceTimer.Stop();
                    _rollUpDebounceTimer.Start();
                }
            }
            SaveFenceState();
            _ = App.SaveCurrentLayoutAsync();
        }

        private void Resize_Left(object sender, MouseButtonEventArgs e) { e.Handled = true; StartNativeResize(1); }
        private void Resize_Right(object sender, MouseButtonEventArgs e) { e.Handled = true; StartNativeResize(2); }
        private void Resize_Top(object sender, MouseButtonEventArgs e) { e.Handled = true; StartNativeResize(3); }
        private void Resize_TopLeft(object sender, MouseButtonEventArgs e) { e.Handled = true; StartNativeResize(4); }
        private void Resize_TopRight(object sender, MouseButtonEventArgs e) { e.Handled = true; StartNativeResize(5); }
        private void Resize_Bottom(object sender, MouseButtonEventArgs e) { e.Handled = true; StartNativeResize(6); }
        private void Resize_BottomLeft(object sender, MouseButtonEventArgs e) { e.Handled = true; StartNativeResize(7); }
        private void Resize_BottomRight(object sender, MouseButtonEventArgs e) { e.Handled = true; StartNativeResize(8); }

        private void TitleText_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2) return; e.Handled = true; TitleText.Visibility = Visibility.Collapsed;
            var layout = Core.FenceTitleLayout.Compute(_titleAlignment, ShowSearch, HeaderGrid?.ActualWidth ?? this.ActualWidth);
            TextBox renameBox = new() { Text = TitleText.Text, Width = 140, Height = 22, BorderThickness = new Thickness(1), HorizontalAlignment = layout.HorizontalAlignment, VerticalAlignment = VerticalAlignment.Center, TextAlignment = layout.TextAlignment, FontFamily = TitleText.FontFamily, FontWeight = FontWeights.SemiBold, Padding = new Thickness(4, 0, 4, 0) };
            System.Windows.Automation.AutomationProperties.SetAutomationId(renameBox, "TitleRenameTextBox");
            System.Windows.Automation.AutomationProperties.SetName(renameBox, "Rename Fence Title");
            ApplyInlineEditorTheme(renameBox);
            TitleStack.Children.Add(renameBox);
            Dispatcher.BeginInvoke(new Action(() => { renameBox.Focus(); Keyboard.Focus(renameBox); renameBox.SelectAll(); }), DispatcherPriority.Input);

            void CommitTitle()
            {
                if (TitleStack.Children.Contains(renameBox))
                {
                    TitleText.Text = renameBox.Text;
                    System.Windows.Automation.AutomationProperties.SetName(this, TitleText.Text ?? string.Empty);
                    if (_tabs.Count == 1) _tabs[0].Title = renameBox.Text;
                    TitleStack.Children.Remove(renameBox);
                    TitleText.Visibility = Visibility.Visible;
                    SaveFenceState();
                }
            }

            renameBox.KeyDown += (s2, e2) => { if (e2.Key == Key.Enter) { CommitTitle(); } else if (e2.Key == Key.Escape) { TitleStack.Children.Remove(renameBox); TitleText.Visibility = Visibility.Visible; } };
            renameBox.LostFocus += (s2, e2) => { CommitTitle(); };
        }

        private static void ApplyInlineEditorTheme(System.Windows.Controls.TextBox box)
        {
            box.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "CustomSurfaceSubtleBrush");
            box.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "CustomTextPrimaryBrush");
            box.SetResourceReference(System.Windows.Controls.Control.BorderBrushProperty, "CustomBorderBrush");
            box.SetResourceReference(System.Windows.Controls.TextBox.CaretBrushProperty, "CustomTextPrimaryBrush");
        }

        private void SearchIcon_Click(object sender, RoutedEventArgs e) => ToggleSearch();

        private void MenuIcon_Click(object sender, RoutedEventArgs e)
            => OpenFenceMenu(sender as UIElement);

        private void ToggleSearch()
        {
            if (SearchBox.Visibility == Visibility.Visible)
            {
                SearchBox.Text = "";
                SearchBox.Visibility = Visibility.Collapsed;

                this.Focus();
            }
            else
            {
                SearchBox.Visibility = Visibility.Visible;
                SearchBox.Focus();
            }
        }

        private void OpenFenceMenu(UIElement? anchor)
        {
            _isContextMenuOpen = true;
            HeaderContextMenu.PlacementTarget = anchor ?? HeaderBorder;
            HeaderContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            HeaderContextMenu.IsOpen = true;
        }

        private bool HandleFenceShortcuts(KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;

            if (e.Key == Key.Escape && SearchBox.Visibility == Visibility.Visible)
            {
                SearchBox.Text = "";
                SearchBox.Visibility = Visibility.Collapsed;
                this.Focus();
                return true;
            }

            if (SearchBox.IsKeyboardFocusWithin) return false;

            switch (e.Key)
            {
                case Key.F when ctrl:
                    ToggleSearch();
                    return true;

                case Key.T when ctrl:
                    AddTabBtn_Click(this, new RoutedEventArgs());
                    return true;

                case Key.F10:
                    OpenFenceMenu(MenuIcon);
                    return true;

                default:
                    return false;
            }
        }

        private void SearchIcon_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            ToggleSearch();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            _searchDebounceTimer.Stop();
            _searchDebounceTimer.Start();
        }
        private async void SearchBox_LostFocus(object sender, RoutedEventArgs e)
        {
            try
            {
                await Task.Delay(50);
                if (this.IsLoaded && !SearchBox.IsFocused && string.IsNullOrWhiteSpace(SearchBox.Text))
                {
                    SearchBox.Visibility = Visibility.Collapsed;
                    if (!this.IsMouseOver && _isRolledUp && _isTemporarilyRevealed)
                    {
                        _rollUpDebounceTimer.Stop();
                        _rollUpDebounceTimer.Start();
                    }
                }
            }
            catch (Exception ex) { LogError("SearchBox_LostFocus", ex); }
        }
        private void SearchBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { SearchBox.Text = ""; SearchBox.Visibility = Visibility.Collapsed; e.Handled = true; this.Focus(); } }

        private void Window_MouseEnter(object sender, MouseEventArgs e)
        {
            _rollUpDebounceTimer.Stop();
            AnimateGhostMode(true);
            if (_isRolledUp && !_isTemporarilyRevealed)
            {
                AnimateReveal();
                _isTemporarilyRevealed = true;
            }
        }

        private void Window_MouseLeave(object sender, MouseEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(SearchBox.Text) && !SearchBox.IsKeyboardFocusWithin)
            {
                SearchBox.Visibility = Visibility.Collapsed;
            }
            if (_isContextMenuOpen || _isDraggingSelectionBox || SearchBox.IsKeyboardFocusWithin || _isManualDragging) return;

            if (Mouse.LeftButton == MouseButtonState.Pressed) return;

            bool isSettingsOpen = Application.Current.Windows.OfType<SettingsWindow>().Any(w => w.IsVisible);
            if (!isSettingsOpen)
            {
                if (_isRolledUp && _isTemporarilyRevealed)
                {
                    _rollUpDebounceTimer.Stop();
                    _rollUpDebounceTimer.Start();
                }
                else
                {
                    AnimateGhostMode(false);
                }
            }
        }

        private void HandleDebouncedRollUp()
        {
            if (this.IsMouseOver || Mouse.LeftButton == MouseButtonState.Pressed || Mouse.RightButton == MouseButtonState.Pressed)
            {
                return;
            }

            if (_isContextMenuOpen || _isDraggingSelectionBox || SearchBox.IsKeyboardFocusWithin || _isManualDragging)
            {
                return;
            }

            bool isSettingsOpen = Application.Current.Windows.OfType<SettingsWindow>().Any(w => w.IsVisible);
            if (!isSettingsOpen)
            {
                AnimateGhostMode(false);
                if (_isRolledUp && _isTemporarilyRevealed)
                {
                    AnimateRollUp();
                    _isTemporarilyRevealed = false;
                }
            }
        }
        private void Window_DragEnter(object sender, DragEventArgs e) { AnimateGhostMode(true); if (_isRolledUp && !_isTemporarilyRevealed) { AnimateReveal(); _isTemporarilyRevealed = true; } }
        private void Window_DragOver(object sender, DragEventArgs e) { AnimateGhostMode(true); if (_isRolledUp && !_isTemporarilyRevealed) { AnimateReveal(); _isTemporarilyRevealed = true; } }
        private void Window_DragLeave(object sender, DragEventArgs e) { Point pt = e.GetPosition(this); if (pt.X <= 2 || pt.Y <= 2 || pt.X >= this.ActualWidth - 2 || pt.Y >= this.ActualHeight - 2) { AnimateGhostMode(false); if (_isRolledUp && _isTemporarilyRevealed) { AnimateRollUp(); _isTemporarilyRevealed = false; } } }

        private void HandleMenuClosed() { _isContextMenuOpen = false; if (!this.IsMouseOver && !_isDraggingSelectionBox) { AnimateGhostMode(false); if (_isRolledUp && _isTemporarilyRevealed) { AnimateRollUp(); _isTemporarilyRevealed = false; } } }

        private void MenuIcon_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) { e.Handled = true; OpenFenceMenu(sender as UIElement); }

        private void Menu_AutoOrganize_Click(object sender, RoutedEventArgs e) { AutoOrganize(); }

        private void AutoOrganize()
        {
            AutoOrganizeDesktop(this);
        }

        public static void AutoOrganizeDesktop(MainWindow? initiator = null)
        {
            try
            {
                string desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                if (!Directory.Exists(desktopPath)) return;

                List<string> desktopFiles = [];
                foreach (string file in Directory.GetFiles(desktopPath))
                {
                    string fileName = Path.GetFileName(file);
                    if (string.IsNullOrWhiteSpace(fileName)) continue;
                    if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) ||
                        fileName.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase) ||
                        fileName.Equals(".ds_store", StringComparison.OrdinalIgnoreCase) ||
                        fileName.StartsWith("~$", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    try
                    {
                        FileAttributes attrs = File.GetAttributes(file);
                        if ((attrs & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0) continue;
                    }
                    catch { continue; }

                    desktopFiles.Add(file);
                }

                if (desktopFiles.Count == 0)
                {
                    MessageBox.Show("No organizable files were found on the desktop.", "Auto Organize", MessageBoxButton.OK, MessageBoxImage.Information); return; } if (MessageBox.Show($"Auto-Organize will sort {desktopFiles.Count} desktop file(s) into categorized fences.\n\nWould you like to proceed?", "Confirm Auto-Organize", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) {
                    return;
                }

                List<MainWindow> openFences = [.. Application.Current.Windows
                    .OfType<MainWindow>()
                    .Where(w => !w._isDeleted && !w._isClosing && !w._isPortal)];

                if (initiator is not null && openFences.Remove(initiator))
                {
                    openFences.Insert(0, initiator);
                }

                HashSet<MainWindow> modifiedExistingFences = [];
                List<string> remainingFiles = [];
                int totalMovedCount = 0;
                HashSet<string> affectedCategoryNames = new(StringComparer.OrdinalIgnoreCase);

                foreach (string file in desktopFiles)
                {
                    string ext = Path.GetExtension(file);
                    MainWindow? matchedCustomFence = null;

                    foreach (MainWindow fence in openFences)
                    {
                        if (MatchesExtensionFilter(ext, fence.AutoSortExtensions))
                        {
                            matchedCustomFence = fence;
                            break;
                        }
                    }

                    if (matchedCustomFence is not null)
                    {
                        if (TryMoveFileIntoFence(matchedCustomFence, file))
                        {
                            modifiedExistingFences.Add(matchedCustomFence);
                            affectedCategoryNames.Add(matchedCustomFence.FenceTitle);
                            totalMovedCount++;
                        }
                    }
                    else
                    {
                        remainingFiles.Add(file);
                    }
                }

                Dictionary<string, (string DefaultExtensions, List<string> Files)> groupedByCategory = new(StringComparer.OrdinalIgnoreCase);
                foreach (string file in remainingFiles)
                {
                    string ext = Path.GetExtension(file);
                    (string categoryTitle, string defaultExts) = ResolveCategoryForExtension(ext);
                    if (!groupedByCategory.TryGetValue(categoryTitle, out var entry))
                    {
                        entry = (defaultExts, []);
                        groupedByCategory[categoryTitle] = entry;
                    }
                    entry.Files.Add(file);
                }

                bool canReuseInitiator = initiator is not null &&
                    !initiator._isPortal &&
                    !initiator._isDeleted &&
                    !initiator._isClosing &&
                    initiator._currentFiles.Count == 0 &&
                    initiator._tabs.Count <= 1 &&
                    string.IsNullOrWhiteSpace(initiator.AutoSortExtensions) &&
                    IsDefaultFenceTitle(initiator.FenceTitle);

                Rect workArea = initiator is not null
                    ? initiator.GetCurrentScreenWorkingAreaLogical()
                    : SystemParameters.WorkArea;

                double fenceWidth = 280;
                double fenceHeight = 320;
                double margin = 24;
                double startLeft = workArea.Left + 40;
                double startTop = workArea.Top + 40;
                int createdFenceCount = 0;

                foreach (var kvp in groupedByCategory)
                {
                    string categoryTitle = kvp.Key;
                    string defaultExtensions = kvp.Value.DefaultExtensions;
                    List<string> categoryFiles = kvp.Value.Files;
                    if (categoryFiles.Count == 0) continue;

                    MainWindow? existingCategoryFence = openFences.FirstOrDefault(f =>
                        string.Equals(f.FenceTitle, categoryTitle, StringComparison.OrdinalIgnoreCase) ||
                        (f._activeTabIndex < f._tabs.Count && string.Equals(f._tabs[f._activeTabIndex].Title, categoryTitle, StringComparison.OrdinalIgnoreCase)));

                    if (existingCategoryFence is null && canReuseInitiator && initiator is not null)
                    {
                        existingCategoryFence = initiator;
                        canReuseInitiator = false;
                        existingCategoryFence.FenceTitle = categoryTitle;
                        existingCategoryFence.AutoSortExtensions = defaultExtensions;
                        if (existingCategoryFence._activeTabIndex < existingCategoryFence._tabs.Count)
                        {
                            existingCategoryFence._tabs[existingCategoryFence._activeTabIndex].Title = categoryTitle;
                            existingCategoryFence._tabs[existingCategoryFence._activeTabIndex].AutoSortExtensions = defaultExtensions;
                        }
                    }

                    if (existingCategoryFence is not null)
                    {
                        if (string.IsNullOrWhiteSpace(existingCategoryFence.AutoSortExtensions) && !string.IsNullOrWhiteSpace(defaultExtensions))
                        {
                            existingCategoryFence.AutoSortExtensions = defaultExtensions;
                            if (existingCategoryFence._activeTabIndex < existingCategoryFence._tabs.Count)
                            {
                                existingCategoryFence._tabs[existingCategoryFence._activeTabIndex].AutoSortExtensions = defaultExtensions;
                            }
                        }

                        foreach (string file in categoryFiles)
                        {
                            if (TryMoveFileIntoFence(existingCategoryFence, file))
                            {
                                modifiedExistingFences.Add(existingCategoryFence);
                                affectedCategoryNames.Add(existingCategoryFence.FenceTitle);
                                totalMovedCount++;
                            }
                        }
                    }
                    else
                    {
                        int col = createdFenceCount % 3;
                        int row = createdFenceCount / 3;
                        double nextLeft = startLeft + col * (fenceWidth + margin);
                        double nextTop = startTop + row * (fenceHeight + margin);

                        if (nextLeft + fenceWidth > workArea.Right)
                        {
                            nextLeft = Math.Max(workArea.Left + 20, workArea.Right - fenceWidth - 20);
                        }
                        if (nextTop + fenceHeight > workArea.Bottom)
                        {
                            nextTop = Math.Max(workArea.Top + 20, workArea.Bottom - fenceHeight - 20);
                        }

                        MainWindow newFence = new(Guid.NewGuid().ToString())
                        {
                            Left = nextLeft,
                            Top = nextTop,
                            Width = fenceWidth,
                            Height = fenceHeight,
                            _expandedLeft = nextLeft,
                            _expandedTop = nextTop,
                            _expandedWidth = fenceWidth,
                            _expandedHeight = fenceHeight
                        };

                        List<string> movedCategoryFiles = [];
                        foreach (string file in categoryFiles)
                        {
                            try
                            {
                                string vaultedPath = newFence.MoveToVault(file);
                                if (!string.Equals(vaultedPath, file, StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
                                {
                                    if (!movedCategoryFiles.Contains(vaultedPath, StringComparer.OrdinalIgnoreCase))
                                    {
                                        movedCategoryFiles.Add(vaultedPath);
                                        totalMovedCount++;
                                    }
                                }
                            }
                            catch { }
                        }

                        if (movedCategoryFiles.Count > 0)
                        {
                            FenceTab initialTab = new()
                            {
                                Title = categoryTitle,
                                Files = movedCategoryFiles,
                                AutoSortExtensions = defaultExtensions,
                                SortMethod = "Name"
                            };
                            newFence.SetInitialTab(initialTab);
                            newFence.FenceTitle = categoryTitle;
                            newFence.AutoSortExtensions = defaultExtensions;
                            newFence.Show();
                            openFences.Add(newFence);
                            affectedCategoryNames.Add(categoryTitle);
                            createdFenceCount++;
                        }
                        else
                        {
                            newFence._isDeleted = true;
                            newFence.Close();
                        }
                    }
                }

                foreach (MainWindow fence in modifiedExistingFences)
                {
                    fence.SaveCurrentTabState();
                    fence.RefreshTabsUI();
                    fence.SaveFenceState();
                }

                if (totalMovedCount > 0)
                {
                    string summary = string.Join(", ", affectedCategoryNames);
                    MessageBox.Show($"Organized {totalMovedCount} desktop file(s) into {affectedCategoryNames.Count} fence(s):\n{summary}", "Auto Organize", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show("No desktop files needed to be organized.", "Auto Organize", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error organizing files: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static bool MatchesExtensionFilter(string fileExtension, string? filterExtensions)
            => Core.Services.AutoOrganizeService.MatchesExtensionFilter(fileExtension, filterExtensions);
        private static (string CategoryTitle, string DefaultExtensions) ResolveCategoryForExtension(string fileExtension)
            => Core.Services.AutoOrganizeService.ResolveCategoryForExtension(fileExtension);

        private static bool IsDefaultFenceTitle(string? title)
            => Core.Services.AutoOrganizeService.IsDefaultFenceTitle(title);

        private static bool TryMoveFileIntoFence(MainWindow targetFence, string desktopFilePath)
        {
            try
            {
                string vaultedPath = targetFence.MoveToVault(desktopFilePath);
                if (!string.Equals(vaultedPath, desktopFilePath, StringComparison.OrdinalIgnoreCase) || !File.Exists(desktopFilePath))
                {
                    if (!targetFence._currentFiles.Contains(vaultedPath, StringComparer.OrdinalIgnoreCase))
                    {
                        targetFence._currentFiles.Add(vaultedPath);
                    }
                    return true;
                }
            }
            catch { }
            return false;
        }

        private void Menu_NewFence_Click(object sender, RoutedEventArgs e) { MainWindow newFence = new(Guid.NewGuid().ToString()) { Left = this.Left + 50, Top = this.Top + 50 }; newFence.Show(); }
        private void Menu_NewTab_Click(object sender, RoutedEventArgs e) { AddTabBtn_Click(sender, e); }
        private void Menu_DeleteFence_Click(object sender, RoutedEventArgs e) { if (MessageBox.Show("Permanently delete this fence?", "Delete", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes) DashboardDelete(); }
        private void Menu_RollUp_Click(object sender, RoutedEventArgs e) { ToggleRollUp(); }
        private void Menu_LockFences_Click(object sender, RoutedEventArgs e) { App.SetLockFences(!_isLocked); }
        private void Menu_Sort_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem clickedSort || clickedSort.Tag is null) return;
            _saveSortMethod = clickedSort.Tag.ToString() ?? "None";
            UpdateViewMenuCheckmarks();
            ApplySorting();
            SaveFenceState();
        }

        private void Menu_IconSize_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem clickedItem || clickedItem.Tag is null) return;
            string tagStr = clickedItem.Tag.ToString() ?? "";
            if (tagStr == "Default") { CurrentIconSize = 48; }
            else if (double.TryParse(tagStr, out double newSize)) { CurrentIconSize = newSize; }
            UpdateViewMenuCheckmarks();
            ApplySorting();
            SaveFenceState();
        }

        private void Menu_TitleAlignment_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem clickedItem || clickedItem.Tag is null) return;
            FenceTitleAlignment = clickedItem.Tag.ToString() ?? Core.FenceTitleAlignment.Left;
            UpdateViewMenuCheckmarks();
            SaveFenceState();
            foreach (var sw in Application.Current.Windows.OfType<SettingsWindow>())
                sw.SyncTitleAlignmentFromFence(this);
        }

        private void Menu_TitleAlignmentApplyAll_Click(object sender, RoutedEventArgs e)
        {
            string targetAlignment = _titleAlignment;
            App.DefaultTitleAlignment = targetAlignment;
            _ = ConfigStore.UpdateAsync(c => c.DefaultTitleAlignment = targetAlignment);

            foreach (Window w in Application.Current.Windows)
            {
                if (w is MainWindow fence && !fence._isDeleted && !fence._isClosing && !fence.IsPendingDeletion)
                {
                    fence.FenceTitleAlignment = targetAlignment;
                    fence.SaveFenceState();
                }
            }
            UpdateViewMenuCheckmarks();
            foreach (var sw in Application.Current.Windows.OfType<SettingsWindow>())
                sw.SyncTitleAlignmentFromFence(null, targetAlignment);
        }

        private void UpdateViewMenuCheckmarks()
        {
            if (MenuSortBy is not null)
            {
                foreach (var item in MenuSortBy.Items.OfType<MenuItem>())
                {
                    item.IsCheckable = true;
                    item.IsChecked = string.Equals(item.Tag as string, _saveSortMethod, StringComparison.OrdinalIgnoreCase);
                }
            }

            if (MenuIconSize is not null)
            {
                string currentSizeTag = ((int)CurrentIconSize).ToString(System.Globalization.CultureInfo.InvariantCulture);
                foreach (var item in MenuIconSize.Items.OfType<MenuItem>())
                {
                    item.IsCheckable = true;
                    item.IsChecked = string.Equals(item.Tag as string, currentSizeTag, StringComparison.OrdinalIgnoreCase);
                }
            }

            if (MenuTitleAlignment is not null)
            {
                foreach (var item in MenuTitleAlignment.Items.OfType<MenuItem>())
                {
                    if (item.Tag is not string alignTag) continue;
                    item.IsCheckable = true;
                    item.IsChecked = string.Equals(alignTag, _titleAlignment, StringComparison.OrdinalIgnoreCase);
                }
            }
        }
        private void Menu_Settings_Click(object sender, RoutedEventArgs e) => App.OpenSettings(this);
        private void Menu_EditColor_Click(object sender, RoutedEventArgs e) => App.OpenSettings(this, "FencesGrid");
        private void Menu_NewPortal_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "Select a folder to mirror in the Portal Fence" };
            if (dialog.ShowDialog() == true) { MainWindow portalFence = new(Guid.NewGuid().ToString()) { Left = this.Left + 50, Top = this.Top + 50 }; portalFence.MakePortal(dialog.FolderName); portalFence.Show(); }
        }

        public void MakePortal(string path)
        {
            _pendingPortalPath = path;
            if (IsLoaded) ApplyPendingPortal();
        }

        private void ApplyPendingPortal()
        {
            string? path = _pendingPortalPath;
            if (string.IsNullOrWhiteSpace(path)) return;
            _pendingPortalPath = null;

            _isPortal = true;
            _portalPath = path;

            if (_activeTabIndex < _tabs.Count)
            {
                _tabs[_activeTabIndex].IsPortal = true;
                _tabs[_activeTabIndex].PortalPath = path;
            }

            try
            {
                TitleText.Text = new DirectoryInfo(path).Name + " (Portal)";
                System.Windows.Automation.AutomationProperties.SetName(this, TitleText.Text ?? string.Empty);
            }
            catch (Exception ex) { LogError("MakePortal title", ex); }

            _ = SetupPortalWatcherAsync();
            SaveFenceState();
        }

        private async Task SetupPortalWatcherAsync()
        {
            DisposePortalWatcher();

            string targetPortalPath = _portalPath;
            if (string.IsNullOrWhiteSpace(targetPortalPath) || !Directory.Exists(targetPortalPath))
            {
                SchedulePortalReconnect();
                return;
            }

            _portalCts = new CancellationTokenSource();
            var token = _portalCts.Token;

            try
            {
                string[] files = await Task.Run(() => Directory.GetFileSystemEntries(targetPortalPath), token);
                if (token.IsCancellationRequested || !_isPortal || !string.Equals(_portalPath, targetPortalPath, StringComparison.OrdinalIgnoreCase))
                    return;

                _currentFiles.Clear();
                _currentFiles.AddRange(files);

                RebuildPortalIcons();
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { LogError("SetupPortalWatcher enumerate", ex); }

            if (token.IsCancellationRequested || !_isPortal || !string.Equals(_portalPath, targetPortalPath, StringComparison.OrdinalIgnoreCase))
                return;

            try
            {
                var watcher = new FileSystemWatcher(targetPortalPath)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.DirectoryName,
                    InternalBufferSize = 65536,
                    EnableRaisingEvents = true
                };
                watcher.Created += Portal_FileChanged;
                watcher.Deleted += Portal_FileChanged;
                watcher.Renamed += Portal_FileChanged;
                _portalErrorHandler = (_, _) => Dispatcher.InvokeAsync(() =>
                {
                    if (!_isPortal || _isDeleted || _isClosing) return;
                    DisposePortalWatcher();
                    SchedulePortalReconnect();
                }, DispatcherPriority.Normal);
                watcher.Error += _portalErrorHandler;

                _portalWatcher = watcher;
            }
            catch (Exception ex)
            {
                LogError("SetupPortalWatcher create", ex);
                SchedulePortalReconnect();
            }
        }

        private void RebuildPortalIcons()
        {
            try
            {
                if (IconPanel is null) return;
                IconPanel.Children.Clear();
                ApplySorting();
            }
            catch (Exception ex) { LogError("RebuildPortalIcons", ex); }
        }

        private void DisposePortalWatcher()
        {
            _portalDebounceTimer?.Stop();
            if (_portalRetryTimer is not null)
            {
                _portalRetryTimer.Stop();
                _portalRetryTimer = null;
            }

            try
            {
                _portalCts?.Cancel();
                _portalCts?.Dispose();
            }
            catch { }
            _portalCts = null;

            var watcher = _portalWatcher;
            var errHandler = _portalErrorHandler;
            _portalWatcher = null;
            _portalErrorHandler = null;
            if (watcher is null) return;

            try
            {
                watcher.EnableRaisingEvents = false;
                watcher.Created -= Portal_FileChanged;
                watcher.Deleted -= Portal_FileChanged;
                watcher.Renamed -= Portal_FileChanged;
                if (errHandler is not null) watcher.Error -= errHandler;
                watcher.Dispose();
            }
            catch (Exception ex) { LogError("DisposePortalWatcher", ex); }
        }

        private void SchedulePortalReconnect()
        {
            if (!_isPortal || _isDeleted || _isClosing) return;
            if (_portalRetryTimer is not null) return;

            bool probing = false;
            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5)
            };
            timer.Tick += async (_, _) =>
            {
                if (!_isPortal || _isDeleted || _isClosing) { timer.Stop(); _portalRetryTimer = null; return; }
                if (probing) return;
                string probePath = _portalPath;
                if (string.IsNullOrWhiteSpace(probePath)) { timer.Stop(); _portalRetryTimer = null; return; }

                probing = true;
                bool exists = false;
                try { exists = await Task.Run(() => Directory.Exists(probePath)); }
                catch { exists = false; }
                finally { probing = false; }

                if (!exists || !_isPortal || _isDeleted || _isClosing || !string.Equals(_portalPath, probePath, StringComparison.OrdinalIgnoreCase))
                    return;

                timer.Stop();
                _portalRetryTimer = null;
                _ = SetupPortalWatcherAsync();
            };

            _portalRetryTimer = timer;
            timer.Start();
        }

        private void Portal_FileChanged(object sender, FileSystemEventArgs e)
        {
            if (_isClosing || _isDeleted || !_isPortal) return;
            Dispatcher.InvokeAsync(() =>
            {
                if (_isClosing || _isDeleted || !_isPortal) return;
                _portalDebounceTimer.Stop();
                _portalDebounceTimer.Start();
            }, DispatcherPriority.Background);
        }

        private async Task RefreshPortalUIAsync()
        {
            if (_isClosing || _isDeleted || !_isPortal) return;
            string targetPortalPath = _portalPath;

            if (string.IsNullOrWhiteSpace(targetPortalPath) || !Directory.Exists(targetPortalPath))
            {
                DisposePortalWatcher();
                if (_currentFiles.Count > 0)
                {
                    _currentFiles.Clear();
                    RebuildPortalIcons();
                }
                SchedulePortalReconnect();
                return;
            }

            try
            {
                _portalCts?.Cancel();
                _portalCts?.Dispose();
            }
            catch { }
            _portalCts = new CancellationTokenSource();
            var token = _portalCts.Token;

            long currentGen = System.Threading.Interlocked.Increment(ref _portalRefreshGeneration);
            try
            {
                string[] newFiles = await Task.Run(() => Directory.GetFileSystemEntries(targetPortalPath), token);
                if (token.IsCancellationRequested || !_isPortal || !string.Equals(_portalPath, targetPortalPath, StringComparison.OrdinalIgnoreCase))
                    return;
                if (currentGen != System.Threading.Interlocked.Read(ref _portalRefreshGeneration)) return;

                var currentSet = new HashSet<string>(_currentFiles, StringComparer.OrdinalIgnoreCase);
                var newSet = new HashSet<string>(newFiles, StringComparer.OrdinalIgnoreCase);

                var toAdd = newFiles.Where(f => !currentSet.Contains(f)).ToList();
                var toRemove = _currentFiles.Where(f => !newSet.Contains(f)).ToList();

                if (toAdd.Count == 0 && toRemove.Count == 0) return;

                foreach (var f in toRemove)
                {
                    _currentFiles.Remove(f);
                    var panel = IconPanel.Children.OfType<StackPanel>().FirstOrDefault(p => string.Equals(p.ToolTip?.ToString(), f, StringComparison.OrdinalIgnoreCase));
                    if (panel != null) IconPanel.Children.Remove(panel);
                }

                var loadToken = _iconLoadCts?.Token ?? CancellationToken.None;
                foreach (var f in toAdd)
                {
                    _currentFiles.Add(f);
                    _ = AddIconToUIAsync(f, loadToken);
                }

                if (_saveSortMethod != "None" && _saveSortMethod != "Custom" && _saveSortMethod != "DateAdd")
                {
                    ApplySorting();
                }
            }
            catch (OperationCanceledException) { }
            catch { }
        }

        private void RefreshTabsUI()
        {
            foreach (var timer in _tabDragTimers) timer.Stop();
            _tabDragTimers.Clear();

            TabBar.SelectionChanged -= TabBar_SelectionChanged;
            TabBar.Items.Clear();

            foreach (var tab in _tabs)
            {
                ListBoxItem item = new() { Tag = tab, Background = Brushes.Transparent };
                System.Windows.Automation.AutomationProperties.SetAutomationId(item, $"Tab_{tab.TabId}");
                System.Windows.Automation.AutomationProperties.SetName(item, tab.Title ?? string.Empty);

                Grid grid = new();
                TextBlock tb = new() { Text = tab.Title, VerticalAlignment = VerticalAlignment.Center };
                TextBox tbox = new() { Text = tab.Title, Visibility = Visibility.Collapsed, Width = 80, BorderThickness = new Thickness(1), Padding = new Thickness(2) };
                System.Windows.Automation.AutomationProperties.SetAutomationId(tbox, "TabRenameTextBox");
                System.Windows.Automation.AutomationProperties.SetName(tbox, "Rename Tab");
                ApplyInlineEditorTheme(tbox);

                grid.Children.Add(tb);
                grid.Children.Add(tbox);
                item.Content = grid;

                ContextMenu menu = new();

                menu.Opened += (s, e) => _isContextMenuOpen = true;
                menu.Closed += (s, e) => HandleMenuClosed();

                MenuItem renameItem = new() { Header = "Rename Tab" };
                renameItem.Click += (s, e) => StartTabRename(tb, tbox, tab);

                MenuItem deleteItem = new() { Header = "Delete Tab" };
                deleteItem.SetResourceReference(MenuItem.ForegroundProperty, "CustomErrorBrush");
                deleteItem.Click += (s, e) => DeleteTab(tab);

                menu.Items.Add(renameItem);
                menu.Items.Add(deleteItem);
                item.ContextMenu = menu;

                item.MouseDoubleClick += (s, e) => { e.Handled = true; StartTabRename(tb, tbox, tab); };
                item.PreviewMouseLeftButtonDown += (s, e) => { _tabDragStartPoint = e.GetPosition(null); };
                item.PreviewMouseMove += (s, e) => { HandleTabDrag(e, item, tab); };

                DispatcherTimer hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
                _tabDragTimers.Add(hoverTimer);
                hoverTimer.Tick += (ts, te) =>
                {
                    hoverTimer.Stop();
                    if (TabBar.SelectedItem != item) TabBar.SelectedItem = item;
                };

                item.AllowDrop = true;
                item.DragEnter += (s, e) => { item.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "CustomSurfaceSelectedBrush"); hoverTimer.Start(); };
                item.DragLeave += (s, e) => { item.Background = Brushes.Transparent; hoverTimer.Stop(); };
                item.Drop += (s, e) => { hoverTimer.Stop(); TabItem_Drop(s, e); };

                TabBar.Items.Add(item);
            }

            TabBarContainer.Visibility = _tabs.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

            if (_tabs.Count == 1) TitleText.Text = _tabs[0].Title;
            else if (string.IsNullOrWhiteSpace(TitleText.Text)) TitleText.Text = "Fluid Fence";
            System.Windows.Automation.AutomationProperties.SetName(this, TitleText.Text ?? string.Empty);

            if (_activeTabIndex >= _tabs.Count) _activeTabIndex = Math.Max(0, _tabs.Count - 1);

            TabBar.SelectedIndex = _activeTabIndex;
            TabBar.SelectionChanged += TabBar_SelectionChanged;

            if (_tabs.Count > 0) LoadTabIntoView(_tabs[_activeTabIndex]);
        }

        private void TabItem_Drop(object sender, DragEventArgs e)
        {
            if (sender is ListBoxItem item) item.Background = Brushes.Transparent;
            if (e.Handled) return;

            if (sender is ListBoxItem listItem && listItem.Tag is FenceTab targetTab)
            {
                if (e.Data.GetDataPresent("TearOffTab"))
                {
                    if (e.Data.GetData("TearOffTab") is FenceTab draggedTab &&
                        e.Data.GetData("SourceFenceId") is string sourceId)
                    {
                        if (sourceId == FenceId)
                        {
                            int oldIndex = _tabs.IndexOf(draggedTab);
                            int newIndex = _tabs.IndexOf(targetTab);

                            if (oldIndex >= 0 && newIndex >= 0 && oldIndex != newIndex)
                            {
                                SaveCurrentTabState();
                                _tabs.RemoveAt(oldIndex);
                                _tabs.Insert(newIndex, draggedTab);
                                _activeTabIndex = newIndex;
                                RefreshTabsUI();
                                SaveFenceState();
                            }

                            e.Effects = DragDropEffects.Copy;
                            e.Handled = true;
                            return;
                        }
                        else
                        {
                            SaveCurrentTabState();
                            TransferTabFiles(draggedTab, sourceId);
                            _tabs.Add(draggedTab);
                            _activeTabIndex = _tabs.Count - 1;
                            RefreshTabsUI();
                            SaveFenceState();

                            e.Effects = DragDropEffects.Move;
                            e.Handled = true;
                            return;
                        }
                    }
                }

                if (targetTab == _tabs[_activeTabIndex]) return;

                if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
                {
                    string? sourceId = e.Data.GetData("FenceSourceId") as string;
                    bool isInternal = (sourceId == FenceId);
                    bool isCopy = (e.KeyStates & DragDropKeyStates.ControlKey) != 0;

                    SaveCurrentTabState();

                    if (isInternal && !isCopy)
                    {
                        foreach (string f in files) _currentFiles.Remove(f);
                    }

                    bool anyMoved = false;
                    foreach (string file in files)
                    {
                        try
                        {
                            if (!targetTab.IsPortal)
                            {
                                string vaultedPath = isCopy ? CopyToVault(file) : MoveToVault(file);
                                if (!targetTab.Files.Contains(vaultedPath, StringComparer.OrdinalIgnoreCase))
                                    targetTab.Files.Add(vaultedPath);
                                if (!isCopy) anyMoved = true;
                            }
                            else
                            {
                                string dest = isCopy ? CopyIntoPortal(file, targetTab.PortalPath) : MoveIntoPortal(file, targetTab.PortalPath);
                                if (!targetTab.Files.Contains(dest, StringComparer.OrdinalIgnoreCase))
                                    targetTab.Files.Add(dest);
                                if (!isCopy) anyMoved = true;
                            }
                        }
                        catch (Exception ex)
                        {
                            LogError($"Drop failed for '{file}'", ex);
                            if (!targetTab.IsPortal && !targetTab.Files.Contains(file, StringComparer.OrdinalIgnoreCase))
                                targetTab.Files.Add(file);
                        }
                    }

                    if (isInternal) ApplySorting();
                    SaveFenceState();
                    e.Effects = isCopy ? DragDropEffects.Copy : (anyMoved ? DragDropEffects.Move : DragDropEffects.None);
                    e.Handled = true;
                }
            }
        }

        private void StartTabRename(TextBlock tb, TextBox tbox, FenceTab tab)
        {
            tb.Visibility = Visibility.Collapsed;
            tbox.Text = tab.Title;
            tbox.Visibility = Visibility.Visible;
            tbox.Focus();
            tbox.SelectAll();
            bool isRenaming = true;

            RoutedEventHandler? lostFocusHandler = null;
            KeyEventHandler? keyDownHandler = null;

            void Detach()
            {
                if (lostFocusHandler is not null) tbox.LostFocus -= lostFocusHandler;
                if (keyDownHandler is not null) tbox.KeyDown -= keyDownHandler;
            }

            void CommitRename()
            {
                if (!isRenaming) return;
                isRenaming = false;
                Detach();
                if (!string.IsNullOrWhiteSpace(tbox.Text))
                {
                    tab.Title = tbox.Text;
                    tb.Text = tbox.Text;
                    if (_tabs.Count == 1)
                    {
                        TitleText.Text = tbox.Text;
                        System.Windows.Automation.AutomationProperties.SetName(this, TitleText.Text ?? string.Empty);
                    }
                }
                tbox.Visibility = Visibility.Collapsed;
                tb.Visibility = Visibility.Visible;
                SaveFenceState();
            }

            lostFocusHandler = (_, _) => CommitRename();
            keyDownHandler = (_, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; CommitRename(); }
                else if (e.Key == Key.Escape) { e.Handled = true; isRenaming = false; Detach(); tbox.Visibility = Visibility.Collapsed; tb.Visibility = Visibility.Visible; }
            };

            tbox.LostFocus += lostFocusHandler;
            tbox.KeyDown += keyDownHandler;
        }

        private async void DeleteTab(FenceTab tab)
        {
            try
            {
                if (_tabs.Count <= 1)
                {
                    MessageBox.Show("You cannot delete the last tab. Delete the Fence instead.", "Delete Tab", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else if (MessageBox.Show($"Delete tab '{tab.Title}' and remove it from this fence?", "Delete Tab", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
                {
                    SaveCurrentTabState();

                    int removedIndex = _tabs.IndexOf(tab);
                    _tabs.Remove(tab);

                    if (!tab.IsPortal && tab.Files.Count > 0)
                    {
                        string storageDir = Core.Services.FenceVaultService.GetStorageDirectory(App.ConfigFolder, FenceId);
                        bool restoreToDesktop = _restoreFilesOnDelete;
                        string desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);

                        foreach (string f in tab.Files)
                        {
                            bool usedByOtherTab = _tabs.Any(t => t.Files.Contains(f, StringComparer.OrdinalIgnoreCase));
                            if (usedByOtherTab) continue;
                            if (!Core.Services.FenceVaultService.IsInsideDirectory(f, storageDir)) continue;

                            if (restoreToDesktop)
                            {
                                try
                                {
                                    bool isDir = Directory.Exists(f);
                                    string dest = Core.Services.FenceVaultService.ResolveVaultCollision(desktopPath, Path.GetFileName(f), isDir);
                                    if (isDir) Directory.Move(f, dest);
                                    else if (File.Exists(f)) File.Move(f, dest);
                                }
                                catch { SendToRecycleBin(f); }
                            }
                            else
                            {
                                SendToRecycleBin(f);
                            }
                        }
                    }

                    if (removedIndex >= 0 && removedIndex < _activeTabIndex)
                    {
                        _activeTabIndex--;
                    }

                    if (_activeTabIndex >= _tabs.Count) _activeTabIndex = Math.Max(0, _tabs.Count - 1);
                    if (_activeTabIndex < 0) _activeTabIndex = 0;

                    RefreshTabsUI();
                    SaveFenceState();
                }

                await Task.Delay(50);
                if (this.IsLoaded && !this.IsMouseOver && !_isContextMenuOpen && !_isDraggingSelectionBox)
                {
                    AnimateGhostMode(false);
                    if (_isRolledUp && _isTemporarilyRevealed)
                    {
                        AnimateRollUp();
                        _isTemporarilyRevealed = false;
                    }
                }
            }
            catch (Exception ex) { LogError("DeleteTab", ex); }
        }

        private void HandleTabDrag(MouseEventArgs e, ListBoxItem item, FenceTab tab)
        {
            if (_isLocked) return;
            if (e.LeftButton == MouseButtonState.Pressed && _tabDragStartPoint.HasValue)
            {
                Point currentPoint = e.GetPosition(null);
                if (Math.Abs(currentPoint.X - _tabDragStartPoint.Value.X) > SystemParameters.MinimumHorizontalDragDistance ||
                    Math.Abs(currentPoint.Y - _tabDragStartPoint.Value.Y) > SystemParameters.MinimumVerticalDragDistance)
                {
                    if (_tabs.Count <= 1) return;

                    SaveCurrentTabState();

                    DataObject dragData = new("TearOffTab", tab);
                    dragData.SetData("SourceFenceId", FenceId);
                    _tabDragStartPoint = null;

                    bool cancelledWithEscape = false;
                    void OnQueryContinueDrag(object? s, QueryContinueDragEventArgs args)
                    {
                        if (args.EscapePressed)
                        {
                            cancelledWithEscape = true;
                            args.Action = DragAction.Cancel;
                        }
                    }

                    item.QueryContinueDrag += OnQueryContinueDrag;
                    DragDropEffects result;
                    try
                    {
                        result = DragDrop.DoDragDrop(item, dragData, DragDropEffects.Move | DragDropEffects.Copy);
                    }
                    finally
                    {
                        item.QueryContinueDrag -= OnQueryContinueDrag;
                    }

                    if (result == DragDropEffects.Copy || cancelledWithEscape)
                    {
                        return;
                    }
                    else if (result == DragDropEffects.None)
                    {
                        var cursor = System.Windows.Forms.Cursor.Position;
                        double newLeft, newTop;
                        try
                        {
                            Point rel = PointFromScreen(new Point(cursor.X, cursor.Y));
                            newLeft = this.Left + rel.X - 50;
                            newTop = this.Top + rel.Y - 20;
                        }
                        catch
                        {
                            PresentationSource? source = PresentationSource.FromVisual(this);
                            double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
                            double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
                            newLeft = (cursor.X / dpiX) - 50;
                            newTop = (cursor.Y / dpiY) - 20;
                        }

                        MainWindow newFence = new(Guid.NewGuid().ToString())
                        {
                            Left = newLeft,
                            Top = newTop,
                            FenceTitleAlignment = this.FenceTitleAlignment
                        };
                        newFence._expandedLeft = newLeft;
                        newFence._expandedTop = newTop;

                        newFence.TransferTabFiles(tab, this.FenceId);
                        _tabs.Remove(tab);
                        RefreshTabsUI();
                        SaveFenceState();

                        newFence.SetInitialTab(tab);
                        newFence.Show();
                        try
                        {
                            Point relToNew = newFence.PointFromScreen(new Point(cursor.X, cursor.Y));
                            double adjustedLeft = newFence.Left + relToNew.X - 50;
                            double adjustedTop = newFence.Top + relToNew.Y - 20;
                            newFence.Left = adjustedLeft;
                            newFence.Top = adjustedTop;
                            newFence._expandedLeft = adjustedLeft;
                            newFence._expandedTop = adjustedTop;
                        }
                        catch { }
                    }
                    else if (result == DragDropEffects.Move)
                    {
                        _tabs.Remove(tab);
                        RefreshTabsUI();
                        SaveFenceState();
                    }
                }
            }
        }

        private void TabBarScroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (TabBarScroller is null || TabBarScroller.ScrollableWidth <= 0) return;
            double offset = TabBarScroller.HorizontalOffset - (e.Delta / 2.0);
            TabBarScroller.ScrollToHorizontalOffset(Math.Clamp(offset, 0, TabBarScroller.ScrollableWidth));
            e.Handled = true;
        }

        private void TabBar_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TabBar.SelectedIndex >= 0 && TabBar.SelectedIndex != _activeTabIndex && TabBar.SelectedIndex < _tabs.Count)
            {
                SaveCurrentTabState();
                _activeTabIndex = TabBar.SelectedIndex;
                LoadTabIntoView(_tabs[_activeTabIndex]);
            }
        }

        private void LoadTabIntoView(FenceTab tab)
        {
            _currentFiles.Clear();
            _currentFiles.AddRange(tab.Files);
            _saveSortMethod = tab.SortMethod;
            AutoSortExtensions = tab.AutoSortExtensions;
            _isPortal = tab.IsPortal;
            _portalPath = tab.PortalPath;

            if (_isPortal)
            {
                IconPanel?.Children.Clear();
                _ = SetupPortalWatcherAsync();
            }
            else
            {
                DisposePortalWatcher();
                ApplySorting();
            }
        }

        private void SaveCurrentTabState()
        {
            if (_activeTabIndex < _tabs.Count)
            {
                _tabs[_activeTabIndex].Files = [.. _currentFiles];
                _tabs[_activeTabIndex].SortMethod = _saveSortMethod;
                _tabs[_activeTabIndex].AutoSortExtensions = AutoSortExtensions;

                _tabs[_activeTabIndex].IsPortal = _isPortal;
                _tabs[_activeTabIndex].PortalPath = _portalPath ?? string.Empty;
            }
        }

        private void AddTabBtn_Click(object sender, RoutedEventArgs e)
        {
            SaveCurrentTabState();
            var newTab = new FenceTab { Title = "New Tab" };
            _tabs.Add(newTab);
            _activeTabIndex = _tabs.Count - 1;
            RefreshTabsUI();
            SaveFenceState();
        }

        private void TransferTabFiles(FenceTab tab, string sourceFenceId)
        {
            if (string.IsNullOrWhiteSpace(sourceFenceId) ||
                Path.GetFileName(sourceFenceId) != sourceFenceId ||
                sourceFenceId is "." or ".." ||
                sourceFenceId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                return;
            }

            string sourceStorageDir = Core.Services.FenceVaultService.GetStorageDirectory(App.ConfigFolder, sourceFenceId);
            string targetStorageDir = Core.Services.FenceVaultService.GetStorageDirectory(App.ConfigFolder, this.FenceId);

            if (!Directory.Exists(sourceStorageDir)) return;
            Directory.CreateDirectory(targetStorageDir);

            for (int i = 0; i < tab.Files.Count; i++)
            {
                string filePath = tab.Files[i];
                if (string.IsNullOrWhiteSpace(filePath)) continue;

                string fullFilePath;
                try { fullFilePath = Path.GetFullPath(filePath); }
                catch { continue; }

                if (Core.Services.FenceVaultService.IsInsideDirectory(fullFilePath, sourceStorageDir))
                {
                    bool isDir = Directory.Exists(fullFilePath);
                    string fileName = Path.GetFileName(fullFilePath);
                    string newPath = Core.Services.FenceVaultService.ResolveVaultCollision(targetStorageDir, fileName, isDir);

                    try
                    {
                        if (isDir) Directory.Move(fullFilePath, newPath);
                        else if (File.Exists(fullFilePath)) File.Move(fullFilePath, newPath);
                        tab.Files[i] = newPath;
                    }
                    catch { }
                }
            }

            try
            {
                if (Directory.Exists(sourceStorageDir) && !Directory.EnumerateFileSystemEntries(sourceStorageDir).Any())
                {
                    Directory.Delete(sourceStorageDir);
                }
            }
            catch { }
        }

        private string MoveIntoPortal(string source, string portalPath)
        {
            bool isDir = Directory.Exists(source);
            string fileName = Path.GetFileName(source);
            string candidate = Path.Combine(portalPath, fileName);

            if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(candidate), StringComparison.OrdinalIgnoreCase))
                return candidate;

            string dest = Core.Services.FenceVaultService.ResolveVaultCollision(portalPath, fileName, isDir);

            string sourceRoot = Path.GetPathRoot(source) ?? "";
            string destRoot = Path.GetPathRoot(dest) ?? "";

            if (sourceRoot.Equals(destRoot, StringComparison.OrdinalIgnoreCase))
            {
                if (isDir) Directory.Move(source, dest);
                else File.Move(source, dest);
            }
            else
            {
                int result = NativeMethods.PerformFileOperation(
                    new WindowInteropHelper(this).Handle, 0x0001, source, dest, 0x0000, out bool aborted);

                if (result != 0 || aborted) throw new IOException(aborted ? "Operation cancelled by user." : $"Shell move reported {result}");
            }

            return dest;
        }

        private string CopyIntoPortal(string source, string portalPath)
        {
            bool isDir = Directory.Exists(source);
            string fileName = Path.GetFileName(source);
            string dest = Core.Services.FenceVaultService.ResolveVaultCollision(portalPath, fileName, isDir);

            if (isDir)
            {
                int result = NativeMethods.PerformFileOperation(
                    new WindowInteropHelper(this).Handle, 0x0002, source, dest, 0x0000, out bool aborted);
                if (result != 0 || aborted) throw new IOException(aborted ? "Copy cancelled by user." : $"Shell copy reported {result}");
            }
            else
            {
                File.Copy(source, dest, overwrite: false);
            }
            return dest;
        }

        private string CopyToVault(string originalPath)
        {
            string storageDir = Core.Services.FenceVaultService.GetStorageDirectory(App.ConfigFolder, FenceId);
            Directory.CreateDirectory(storageDir);
            bool isDir = Directory.Exists(originalPath);
            string newPath = Core.Services.FenceVaultService.ResolveVaultCollision(storageDir, Path.GetFileName(originalPath), isDir);

            try
            {
                if (isDir)
                {
                    int res = NativeMethods.PerformFileOperation(new WindowInteropHelper(this).Handle, 0x0002, originalPath, newPath, 0x0000, out bool aborted);
                    if (res != 0 || aborted) return originalPath;
                }
                else if (File.Exists(originalPath))
                {
                    File.Copy(originalPath, newPath, overwrite: false);
                }
                return newPath;
            }
            catch (Exception ex)
            {
                LogError("CopyToVault", ex);
                return originalPath;
            }
        }

        private string MoveToVault(string originalPath)
        {
            string storageDir = Core.Services.FenceVaultService.GetStorageDirectory(App.ConfigFolder, FenceId);
            Directory.CreateDirectory(storageDir);
            if (Core.Services.FenceVaultService.IsDirectChildOfDirectory(originalPath, storageDir)) return originalPath;

            bool isDir = Directory.Exists(originalPath);
            string newPath = Core.Services.FenceVaultService.ResolveVaultCollision(storageDir, Path.GetFileName(originalPath), isDir);

            try
            {
                string sourceRoot = Path.GetPathRoot(originalPath) ?? "";
                string destRoot = Path.GetPathRoot(newPath) ?? "";

                if (sourceRoot.Equals(destRoot, StringComparison.OrdinalIgnoreCase))
                {
                    if (isDir) Directory.Move(originalPath, newPath);
                    else if (File.Exists(originalPath)) File.Move(originalPath, newPath);
                }
                else
                {
                    int res = NativeMethods.PerformFileOperation(new WindowInteropHelper(this).Handle, 0x0001, originalPath, newPath, 0x0000, out bool aborted);
                    if (res != 0 || aborted) return originalPath;
                }
            }
            catch (Exception ex)
            {
                LogError("MoveToVault", ex);
                return originalPath;
            }

            return newPath;
        }

        private void SendToRecycleBin(string path)
        {
            // 0x0040 = FOF_ALLOWUNDO, 0x0010 = FOF_NOCONFIRMATION, 0x0004 = FOF_SILENT
            try { if (!File.Exists(path) && !Directory.Exists(path)) return; _ = NativeMethods.PerformFileOperation(new WindowInteropHelper(this).Handle, 0x0003, path, null, 0x0040 | 0x0010 | 0x0004); } catch (Exception ex) { LogError($"Recycle Bin Error: {path}", ex); }
        }

        private void RemoveFileFromVaultAndList(string filePath)
        {
            bool isUsedElsewhere = false;
            for (int i = 0; i < _tabs.Count; i++)
            {
                if (i != _activeTabIndex && _tabs[i].Files.Contains(filePath, StringComparer.OrdinalIgnoreCase))
                {
                    isUsedElsewhere = true;
                    break;
                }
            }

            if (!isUsedElsewhere)
            {
                string storageDir = Core.Services.FenceVaultService.GetStorageDirectory(App.ConfigFolder, FenceId);
                if (_isPortal || Core.Services.FenceVaultService.IsInsideDirectory(filePath, storageDir))
                {
                    try { SendToRecycleBin(filePath); } catch { }
                }
            }

            _currentFiles.Remove(filePath);
        }

        private void ApplySorting()
        {
            if (_saveSortMethod != "None" && _saveSortMethod != "DateAdd" && _saveSortMethod != "Custom")
            {
                try
                {
                    switch (_saveSortMethod)
                    {
                        case "Name":
                        {
                            var keys = new Dictionary<string, string>(_currentFiles.Count, StringComparer.OrdinalIgnoreCase);
                            foreach (var f in _currentFiles) keys[f] = Path.GetFileName(f);
                            _currentFiles.Sort((a, b) => string.Compare(keys.GetValueOrDefault(a), keys.GetValueOrDefault(b), StringComparison.OrdinalIgnoreCase));
                            break;
                        }
                        case "Size":
                        {
                            var keys = new Dictionary<string, long>(_currentFiles.Count, StringComparer.OrdinalIgnoreCase);
                            foreach (var f in _currentFiles) keys[f] = GetFileSize(f);
                            _currentFiles.Sort((a, b) => keys.GetValueOrDefault(b).CompareTo(keys.GetValueOrDefault(a)));
                            break;
                        }
                        case "Type":
                        {
                            var keys = new Dictionary<string, string>(_currentFiles.Count, StringComparer.OrdinalIgnoreCase);
                            foreach (var f in _currentFiles) keys[f] = Path.GetExtension(f);
                            _currentFiles.Sort((a, b) => string.Compare(keys.GetValueOrDefault(a), keys.GetValueOrDefault(b), StringComparison.OrdinalIgnoreCase));
                            break;
                        }
                        case "DateMod":
                        {
                            var keys = new Dictionary<string, DateTime>(_currentFiles.Count, StringComparer.OrdinalIgnoreCase);
                            foreach (var f in _currentFiles) { try { keys[f] = File.GetLastWriteTimeUtc(f); } catch { keys[f] = DateTime.MinValue; } }
                            _currentFiles.Sort((a, b) => keys.GetValueOrDefault(b).CompareTo(keys.GetValueOrDefault(a)));
                            break;
                        }
                        case "DateCre":
                        {
                            var keys = new Dictionary<string, DateTime>(_currentFiles.Count, StringComparer.OrdinalIgnoreCase);
                            foreach (var f in _currentFiles) { try { keys[f] = File.GetCreationTimeUtc(f); } catch { keys[f] = DateTime.MinValue; } }
                            _currentFiles.Sort((a, b) => keys.GetValueOrDefault(b).CompareTo(keys.GetValueOrDefault(a)));
                            break;
                        }
                    }
                }
                catch { }
            }
            RefreshIconUI();
        }

        private static long GetFileSize(string path) { try { return new FileInfo(path).Length; } catch { return 0; } }

        public void RefreshIconUI()
        {
            var existingByPath = new Dictionary<string, Queue<StackPanel>>(StringComparer.OrdinalIgnoreCase);
            foreach (StackPanel existing in IconPanel.Children.OfType<StackPanel>())
            {
                if (existing.ToolTip is string key)
                {
                    if (!existingByPath.TryGetValue(key, out var queue))
                    {
                        queue = new Queue<StackPanel>();
                        existingByPath[key] = queue;
                    }
                    queue.Enqueue(existing);
                }
            }

            try { _iconLoadCts?.Cancel(); _iconLoadCts?.Dispose(); } catch { }
            _iconLoadCts = new CancellationTokenSource();
            var loadToken = _iconLoadCts.Token;

            IconPanel.Children.Clear();
            ClearSelection();

            if (_currentFiles.Count == 0)
            {
                var emptyHint = new TextBlock { Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Text = "Drop shortcuts here..." };
                emptyHint.SetResourceReference(TextBlock.ForegroundProperty, "CustomTextSecondaryBrush");
                IconPanel.Children.Add(emptyHint);
                return;
            }

            string searchQuery = SearchBox.Text;
            double expectedWidth = CurrentIconSize + 24;
            foreach (string file in _currentFiles)
            {
                if (!string.IsNullOrWhiteSpace(searchQuery) &&
                    !Path.GetFileName(file.AsSpan()).Contains(searchQuery.AsSpan(), StringComparison.OrdinalIgnoreCase))
                    continue;

                StackPanel? panel = null;
                if (existingByPath.TryGetValue(file, out var queue) && queue.Count > 0)
                {
                    var candidate = queue.Dequeue();
                    if (Math.Abs(candidate.Width - expectedWidth) < 0.01)
                        panel = candidate;
                }

                if (panel is not null)
                {
                    IconPanel.Children.Add(panel);
                }
                else
                {
                    _ = AddIconToUIAsync(file, loadToken);
                }
            }
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (e.Handled) return;

            if (e.Data.GetDataPresent("TearOffTab"))
            {
                if (e.Data.GetData("TearOffTab") is FenceTab tab &&
                    e.Data.GetData("SourceFenceId") is string sourceId)
                {
                    if (sourceId == FenceId)
                    {
                        e.Effects = DragDropEffects.Copy;
                        e.Handled = true;
                        return;
                    }
                    else
                    {
                        SaveCurrentTabState();
                        TransferTabFiles(tab, sourceId);
                        _tabs.Add(tab);
                        _activeTabIndex = _tabs.Count - 1;
                        RefreshTabsUI();
                        SaveFenceState();
                        e.Effects = DragDropEffects.Move;
                        e.Handled = true;
                        return;
                    }
                }
            }

            if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                SaveCurrentTabState();

                string? sourceId = e.Data.GetData("FenceSourceId") as string;
                bool isInternal = (sourceId == FenceId);
                bool isCopy = (e.KeyStates & DragDropKeyStates.ControlKey) != 0;
                int insertIndex = _currentFiles.Count;
                Point dropPoint = e.GetPosition(IconPanel);
                for (int i = 0; i < IconPanel.Children.Count; i++) { if (IconPanel.Children[i] is FrameworkElement child) { Point childPos = child.TranslatePoint(new Point(0, 0), IconPanel); if (dropPoint.Y >= childPos.Y && dropPoint.Y <= childPos.Y + child.ActualHeight) { if (dropPoint.X < childPos.X + (child.ActualWidth / 2)) { insertIndex = i; break; } } else if (dropPoint.Y < childPos.Y) { insertIndex = i; break; } } }
                string? targetPath = null; if (insertIndex < _currentFiles.Count) targetPath = _currentFiles[insertIndex];
                if (isInternal) { foreach (string f in files) _currentFiles.Remove(f); int finalIndex = _currentFiles.Count; if (targetPath is not null) { finalIndex = _currentFiles.IndexOf(targetPath); if (finalIndex < 0) finalIndex = _currentFiles.Count; } foreach (string f in files) { _currentFiles.Insert(finalIndex, f); finalIndex++; } _saveSortMethod = "Custom"; ApplySorting(); SaveFenceState(); e.Effects = DragDropEffects.None; e.Handled = true; return; }

                List<string> processedFiles = [];
                bool anyMoved = false;
                foreach (string file in files)
                {
                    try
                    {
                        if (!_isPortal)
                        {
                            string vaultedPath = isCopy ? CopyToVault(file) : MoveToVault(file);
                            if (!_currentFiles.Contains(vaultedPath, StringComparer.OrdinalIgnoreCase))
                                processedFiles.Add(vaultedPath);
                            if (!isCopy && !string.Equals(vaultedPath, file, StringComparison.OrdinalIgnoreCase))
                                anyMoved = true;
                        }
                        else
                        {
                            string dest = isCopy ? CopyIntoPortal(file, _portalPath) : MoveIntoPortal(file, _portalPath);
                            if (!_currentFiles.Contains(dest, StringComparer.OrdinalIgnoreCase))
                                processedFiles.Add(dest);
                            if (!isCopy) anyMoved = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        LogError($"Window_Drop failed for '{file}'", ex);
                        if (!_isPortal && !_currentFiles.Contains(file, StringComparer.OrdinalIgnoreCase))
                            processedFiles.Add(file);
                    }
                }
                int extFinalIndex = _currentFiles.Count; if (targetPath is not null) { extFinalIndex = _currentFiles.IndexOf(targetPath); if (extFinalIndex < 0) extFinalIndex = _currentFiles.Count; }
                foreach (string pf in processedFiles) { _currentFiles.Insert(extFinalIndex, pf); extFinalIndex++; }
                if (string.IsNullOrEmpty(_saveSortMethod) || _saveSortMethod == "None")
                {
                    _saveSortMethod = "Custom";
                }
                ApplySorting();
                SaveFenceState();
                if (!string.IsNullOrEmpty(sourceId) && sourceId != FenceId)
                    e.Effects = isCopy ? DragDropEffects.Copy : (anyMoved ? DragDropEffects.Move : DragDropEffects.None);
                else
                    e.Effects = DragDropEffects.None;
            }
        }

        private async Task AddIconToUIAsync(string file, CancellationToken loadToken = default)
        {
            string currentFilePath = file; double containerWidth = CurrentIconSize + 24;
            StackPanel itemContainer = new()
            {
                Orientation = Orientation.Vertical,
                Margin = new Thickness(8, 3, 8, 3),
                Width = containerWidth,
                ToolTip = currentFilePath,
                Background = Brushes.Transparent,
                AllowDrop = true,
                Focusable = true,
                FocusVisualStyle = null
            };

            double imageHeight = CurrentIconSize;
            Image iconImage = new() { Width = CurrentIconSize, Height = imageHeight, Margin = new Thickness(0), SnapsToDevicePixels = true, UseLayoutRounding = true, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(iconImage, BitmapScalingMode.HighQuality);

            string fileExt = Path.GetExtension(currentFilePath);
            string nameWithoutExt = Path.GetFileNameWithoutExtension(currentFilePath);
            bool isShortcutOrUrl = fileExt.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || fileExt.Equals(".url", StringComparison.OrdinalIgnoreCase);
            bool hasDoubleExt = !string.IsNullOrEmpty(Path.GetExtension(nameWithoutExt));
            string displayLabel = Directory.Exists(currentFilePath)
                ? Path.GetFileName(currentFilePath)
                : ((isShortcutOrUrl && !hasDoubleExt)
                    ? nameWithoutExt
                    : ((hasDoubleExt && Core.Services.ShellLinkParser.IsDangerousExtension(fileExt))
                        ? Path.GetFileName(currentFilePath)
                        : (isShortcutOrUrl ? nameWithoutExt : Path.GetFileName(currentFilePath))));

            Border imageBorder = new()
            {
                Width = CurrentIconSize,
                Height = imageHeight,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 8, 0, 5),
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(0),
                Child = iconImage,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(1.0, 1.0)
            };
            itemContainer.MouseEnter += (_, _) =>
            {
                if (imageBorder.RenderTransform is ScaleTransform st)
                {
                    st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.05, TimeSpan.FromMilliseconds(150)) { EasingFunction = _easeOutQuart });
                    st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.05, TimeSpan.FromMilliseconds(150)) { EasingFunction = _easeOutQuart });
                }
            };
            itemContainer.MouseLeave += (_, _) =>
            {
                if (imageBorder.RenderTransform is ScaleTransform st)
                {
                    st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = _easeOutQuart });
                    st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = _easeOutQuart });
                }
            };

            TextBlock textBlock = new() { Text = displayLabel, Margin = new Thickness(2, 0, 2, 6), TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, FontSize = 11, TextWrapping = TextWrapping.Wrap, MaxHeight = 35 };
            textBlock.SetResourceReference(TextBlock.ForegroundProperty, "CustomTextPrimaryBrush");
            textBlock.Effect = null;
            imageBorder.SetResourceReference(Border.BorderBrushProperty, "CustomBorderSubtleBrush");

            System.Windows.Automation.AutomationProperties.SetAutomationId(itemContainer, $"Icon_{Path.GetFileName(currentFilePath)}");
            System.Windows.Automation.AutomationProperties.SetName(itemContainer, textBlock.Text);

            ContextMenu rightClickMenu = new();
            MenuItem renameItem = new() { Header = "Rename File" }; MenuItem removeItem = new() { Header = "Remove from Fence" };
            removeItem.Click += (_, _) => { if (_isPortal) { if (MessageBox.Show("This is a Folder Portal.\n\nDeleting items here will send the actual files on your computer to the Recycle Bin. Are you sure you want to delete?", "Confirm Delete", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return; } if (_selectedItems.Count > 1 && _selectedItems.Contains(itemContainer)) { foreach (StackPanel selectedPanel in _selectedItems.ToList()) { if (selectedPanel.ToolTip is string path) RemoveFileFromVaultAndList(path); } } else { RemoveFileFromVaultAndList(currentFilePath); } ClearSelection(); ApplySorting(); SaveFenceState(); };

            void TriggerRename()
            {
                textBlock.Visibility = Visibility.Collapsed;
                TextBox renameBox = new()
                {
                    Text = textBlock.Text,
                    Width = containerWidth,
                    Margin = new Thickness(-5, 0, -5, 0),
                    BorderThickness = new Thickness(1),
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    Padding = new Thickness(2)
                };
                System.Windows.Automation.AutomationProperties.SetAutomationId(renameBox, "IconRenameTextBox");
                System.Windows.Automation.AutomationProperties.SetName(renameBox, "Rename File");
                ApplyInlineEditorTheme(renameBox);
                itemContainer.Children.Add(renameBox);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    renameBox.Focus();
                    Keyboard.Focus(renameBox);
                    renameBox.SelectAll();
                }), DispatcherPriority.Input);

                bool isHandlingRename = false;

                void EndRenameEditor()
                {
                    if (itemContainer.Children.Contains(renameBox))
                    {
                        itemContainer.Children.Remove(renameBox);
                        textBlock.Visibility = Visibility.Visible;
                    }
                }

                void CommitRename()
                {
                    if (isHandlingRename) return;
                    isHandlingRename = true;
                    try
                    {
                        string proposedName = renameBox.Text.Trim();
                        string currentName = textBlock.Text.Trim();

                        if (string.Equals(proposedName, currentName, StringComparison.Ordinal))
                        {
                            EndRenameEditor();
                            return;
                        }

                        if (!string.IsNullOrWhiteSpace(proposedName) &&
                            proposedName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                            !proposedName.Contains('/') && !proposedName.Contains('\\') &&
                            proposedName != "." && proposedName != ".." &&
                            string.Equals(Core.Services.FenceVaultService.SanitizeFenceId(proposedName), proposedName, StringComparison.Ordinal))
                        {
                            string? dir = Path.GetDirectoryName(currentFilePath);
                            bool isDirectory = Directory.Exists(currentFilePath);
                            string ext = isDirectory ? string.Empty : Path.GetExtension(currentFilePath);
                            if (dir is not null)
                            {
                                string finalFileName = (!string.IsNullOrEmpty(ext) && proposedName.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                                    ? proposedName
                                    : proposedName + ext;
                                string newPath = Path.GetFullPath(Path.Combine(dir, finalFileName));
                                string fullDir = Path.GetFullPath(dir);

                                if (newPath.StartsWith(fullDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(Path.GetDirectoryName(newPath), fullDir, StringComparison.OrdinalIgnoreCase))
                                {
                                    bool isCaseOnlyChange = string.Equals(currentFilePath, newPath, StringComparison.OrdinalIgnoreCase);

                                    bool isDestinationInUseByFence = !isCaseOnlyChange && (
                                        _currentFiles.Any(f => string.Equals(f, newPath, StringComparison.OrdinalIgnoreCase)) ||
                                        _tabs.Any(t => t.Files.Any(f => string.Equals(f, newPath, StringComparison.OrdinalIgnoreCase)))
                                    );

                                    if (isDestinationInUseByFence)
                                    {
                                        MessageBox.Show(
                                            $"An item named '{proposedName}' already exists in this fence.\n\nPlease choose a different name.",
                                            "Cannot Rename",
                                            MessageBoxButton.OK,
                                            MessageBoxImage.Warning);

                                        isHandlingRename = false;
                                        Dispatcher.BeginInvoke(new Action(() =>
                                        {
                                            renameBox.Focus();
                                            renameBox.SelectAll();
                                        }), DispatcherPriority.Input);
                                        return;
                                    }

                                    bool targetExistsOnDisk = isDirectory ? Directory.Exists(newPath) : File.Exists(newPath);

                                    if (targetExistsOnDisk && !isCaseOnlyChange)
                                    {
                                        if (_isPortal)
                                        {
                                            if (MessageBox.Show(
                                                $"A file named '{finalFileName}' already exists in this folder.\n\nDo you want to replace it?",
                                                "Confirm Rename",
                                                MessageBoxButton.YesNo,
                                                MessageBoxImage.Warning) != MessageBoxResult.Yes)
                                            {
                                                isHandlingRename = false;
                                                Dispatcher.BeginInvoke(new Action(() =>
                                                {
                                                    renameBox.Focus();
                                                    renameBox.SelectAll();
                                                }), DispatcherPriority.Input);
                                                return;
                                            }
                                            SendToRecycleBin(newPath);
                                        }
                                        else
                                        {
                                            try { SendToRecycleBin(newPath); } catch { }
                                            try { if (File.Exists(newPath)) File.Delete(newPath); } catch { }
                                        }
                                    }

                                    if (isDirectory)
                                    {
                                        if (isCaseOnlyChange)
                                        {
                                            string tempPath = Path.Combine(dir, $"{proposedName}_{Guid.NewGuid():N}{ext}");
                                            Directory.Move(currentFilePath, tempPath);
                                            Directory.Move(tempPath, newPath);
                                        }
                                        else
                                        {
                                            Directory.Move(currentFilePath, newPath);
                                        }
                                    }
                                    else
                                    {
                                        File.Move(currentFilePath, newPath, overwrite: true);
                                    }

                                    int fileIndex = _currentFiles.IndexOf(currentFilePath);
                                    if (fileIndex >= 0) _currentFiles[fileIndex] = newPath;
                                    else _currentFiles.Add(newPath);

                                    foreach (var otherTab in _tabs)
                                    {
                                        for (int ti = 0; ti < otherTab.Files.Count; ti++)
                                        {
                                            if (string.Equals(otherTab.Files[ti], currentFilePath, StringComparison.OrdinalIgnoreCase))
                                                otherTab.Files[ti] = newPath;
                                        }
                                    }

                                    SaveCurrentTabState();
                                    ApplySorting();
                                    SaveFenceState();
                                    return;
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        LogError($"Rename Failed: {currentFilePath}", ex);
                        MessageBox.Show($"Could not rename item: {ex.Message}", "Rename Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    }

                    EndRenameEditor();
                }

                renameBox.KeyDown += (_, e2) =>
                {
                    if (e2.Key == Key.Enter)
                    {
                        e2.Handled = true;
                        CommitRename();
                    }
                    else if (e2.Key == Key.Escape)
                    {
                        e2.Handled = true;
                        isHandlingRename = true;
                        EndRenameEditor();
                    }
                };
                renameBox.LostFocus += (_, _) => { CommitRename(); };
            }

            renameItem.Click += (_, _) => TriggerRename();
            rightClickMenu.Items.Add(renameItem);
            rightClickMenu.Items.Add(removeItem);
            itemContainer.ContextMenu = rightClickMenu;
            rightClickMenu.Opened += (_, _) => _isContextMenuOpen = true;
            rightClickMenu.Closed += (_, _) => HandleMenuClosed();
            textBlock.MouseLeftButtonDown += (_, args) => { if (args.ClickCount == 2) return; args.Handled = true; TriggerRename(); };
            Point? dragStartPoint = null;

            itemContainer.PreviewMouseLeftButtonDown += (_, args) => { this.Focus(); dragStartPoint = args.GetPosition(null); bool isCtrlPressed = Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl); if (isCtrlPressed) { if (_selectedItems.Contains(itemContainer)) { itemContainer.Background = Brushes.Transparent; _selectedItems.Remove(itemContainer); } else { itemContainer.Background = HighlightBrush; _selectedItems.Add(itemContainer); } } else if (!_selectedItems.Contains(itemContainer)) { ClearSelection(); itemContainer.Background = HighlightBrush; _selectedItems.Add(itemContainer); } };
            itemContainer.PreviewMouseRightButtonDown += (_, _) => { if (!_selectedItems.Contains(itemContainer)) { ClearSelection(); itemContainer.Background = HighlightBrush; _selectedItems.Add(itemContainer); } };
            itemContainer.PreviewMouseMove += (_, args) => { if (args.LeftButton == MouseButtonState.Pressed && dragStartPoint.HasValue) { Point currentPoint = args.GetPosition(null); if (Math.Abs(currentPoint.X - dragStartPoint.Value.X) > SystemParameters.MinimumHorizontalDragDistance || Math.Abs(currentPoint.Y - dragStartPoint.Value.Y) > SystemParameters.MinimumVerticalDragDistance) { string[] draggedFiles; if (_selectedItems.Contains(itemContainer) && _selectedItems.Count > 1) { draggedFiles = [.. _selectedItems.Select(panel => panel.ToolTip.ToString()!)]; } else { draggedFiles = [currentFilePath]; } DataObject dragData = new(DataFormats.FileDrop, draggedFiles); dragData.SetData("FenceSourceId", FenceId); DragDropEffects result = DragDrop.DoDragDrop(itemContainer, dragData, DragDropEffects.Move | DragDropEffects.Copy); if (result == DragDropEffects.Move) { foreach (string f in draggedFiles) _currentFiles.Remove(f); ClearSelection(); ApplySorting(); SaveFenceState(); } dragStartPoint = null; } } };
            void LaunchItem()
            {
                if (File.Exists(currentFilePath) || Directory.Exists(currentFilePath))
                {
                    try
                    {
                        if (_isPortal && !ConfirmPortalLaunch(currentFilePath)) return;
                        string? workDir = Path.GetDirectoryName(currentFilePath);
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = currentFilePath,
                            WorkingDirectory = string.IsNullOrEmpty(workDir) ? string.Empty : workDir,
                            UseShellExecute = true
                        });
                    }
                    catch (Exception ex) { MessageBox.Show($"Could not open file.\nError: {ex.Message}", "Launch Error"); }
                }
                else
                {
                    MessageBox.Show("This file or folder no longer exists.", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    _currentFiles.Remove(currentFilePath);
                    RefreshIconUI();
                    SaveFenceState();
                }
            }

            itemContainer.GotKeyboardFocus += (_, _) =>
            {
                if (!_selectedItems.Contains(itemContainer) && Keyboard.Modifiers == ModifierKeys.None)
                {
                    ClearSelection();
                    itemContainer.Background = HighlightBrush;
                    _selectedItems.Add(itemContainer);
                }
            };
            itemContainer.KeyDown += (_, args) =>
            {
                if (args.OriginalSource is TextBox) return;
                if (args.Key is Key.Enter or Key.Space)
                {
                    args.Handled = true;
                    LaunchItem();
                }
                else if (args.Key == Key.F2)
                {
                    args.Handled = true;
                    TriggerRename();
                }
                else if (args.Key is Key.Left or Key.Right or Key.Up or Key.Down)
                {
                    var items = IconPanel.Children.OfType<StackPanel>().ToList();
                    int idx = items.IndexOf(itemContainer);
                    if (idx < 0 || items.Count <= 1) return;
                    double panelWidth = IconPanel.ActualWidth > 0 ? IconPanel.ActualWidth : 220;
                    double cellWidth = containerWidth + 16;
                    int cols = Math.Max(1, (int)(panelWidth / cellWidth));
                    int delta = args.Key switch
                    {
                        Key.Left => -1,
                        Key.Right => 1,
                        Key.Up => -cols,
                        Key.Down => cols,
                        _ => 0
                    };
                    int next = Math.Clamp(idx + delta, 0, items.Count - 1);
                    if (next != idx)
                    {
                        items[next].Focus();
                        args.Handled = true;
                    }
                }
            };
            itemContainer.MouseDown += (_, args) =>
            {
                if (args.ClickCount == 2 && args.ChangedButton == MouseButton.Left)
                {
                    LaunchItem();
                }
            };

            itemContainer.Children.Add(imageBorder);
            itemContainer.Children.Add(textBlock);
            IconPanel.Children.Add(itemContainer);

            try
            {
                double dpiScale = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
                int requestedPx = Math.Clamp((int)Math.Ceiling(CurrentIconSize * dpiScale), 48, 256);

                ImageSource? fetchedSource = null;
                await _iconSemaphore.WaitAsync(loadToken);
                try
                {
                    if (!loadToken.IsCancellationRequested)
                        fetchedSource = await Task.Run(() => GetHighResIcon(currentFilePath, requestedPx), loadToken);
                }
                finally
                {
                    try { _iconSemaphore.Release(); } catch (ObjectDisposedException) { }
                }

                if (!loadToken.IsCancellationRequested && fetchedSource is not null)
                {
                    iconImage.Source = fetchedSource;
                    RenderOptions.SetBitmapScalingMode(iconImage, BitmapScalingMode.HighQuality);
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { LogError($"Async Icon Failure: {currentFilePath}", ex); }
        }

        private static bool ConfirmPortalLaunch(string filePath)
        {
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext == ".lnk")
            {
                var info = Core.Services.ShellLinkParser.ParseLnk(filePath);
                bool hasTarget = !string.IsNullOrWhiteSpace(info.TargetPath);
                bool isUnc = Core.Services.ShellLinkParser.IsUncPath(info.TargetPath)
                    || Core.Services.ShellLinkParser.IsUncPath(info.WorkingDirectory);
                bool targetExists = hasTarget && !isUnc && (File.Exists(info.TargetPath) || Directory.Exists(info.TargetPath));
                bool isDangerousTarget = !hasTarget || isUnc || !targetExists
                    || Core.Services.ShellLinkParser.IsDangerousExtension(info.TargetPath)
                    || !string.IsNullOrWhiteSpace(info.Arguments);

                if (isDangerousTarget)
                {
                    string targetDisplay = hasTarget ? info.TargetPath : "(unresolved target)";
                    string details = $"\"{Path.GetFileName(filePath)}\" is a shortcut pointing to:\n{targetDisplay}";
                    if (!string.IsNullOrWhiteSpace(info.Arguments))
                        details += $"\n\nArguments:\n{info.Arguments}";
                    if (!string.IsNullOrWhiteSpace(info.WorkingDirectory))
                        details += $"\n\nWorking folder:\n{info.WorkingDirectory}";
                    if (isUnc)
                        details += "\n\nWarning: This target is a remote network (UNC) path.";
                    details += "\n\nAre you sure you want to run this shortcut from this Folder Portal?";

                    return MessageBox.Show(details, "Security Confirmation", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
                }
                return true;
            }

            if (ext == ".url")
            {
                var urlInfo = Core.Services.ShellLinkParser.ParseUrlFile(filePath);
                string targetDisplay = string.IsNullOrWhiteSpace(urlInfo.Url) ? "(unknown URL)" : urlInfo.Url;
                return MessageBox.Show(
                    $"\"{Path.GetFileName(filePath)}\" opens the following destination:\n{targetDisplay}\n\nAre you sure you want to open it from this Folder Portal?",
                    "Security Confirmation", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
            }

            if (Core.Services.ShellLinkParser.IsDangerousExtension(ext))
            {
                return MessageBox.Show(
                    $"\"{Path.GetFileName(filePath)}\" is an executable, script, or container file.\n\nAre you sure you want to run this file from this Folder Portal?",
                    "Security Confirmation", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
            }

            return true;
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime Stamp, ImageSource Source)>
            _iconCache = new(StringComparer.OrdinalIgnoreCase);

        private static int BucketIconSize(int requestedPx) =>
            requestedPx <= 64 ? 64 : requestedPx <= 128 ? 128 : 256;

        private static string ResolveShortcutIconTarget(string shortcutPath)
        {
            var info = Core.Services.ShellLinkParser.ParseLnk(shortcutPath);
            if (!string.IsNullOrWhiteSpace(info.TargetPath))
            {
                if (Core.Services.ShellLinkParser.IsUncPath(info.TargetPath))
                    return info.TargetPath;
                if (File.Exists(info.TargetPath) || Directory.Exists(info.TargetPath))
                    return info.TargetPath;
            }

            if (!string.IsNullOrWhiteSpace(info.IconLocation))
            {
                int commaIdx = info.IconLocation.IndexOf(',');
                ReadOnlySpan<char> rawIcon = commaIdx >= 0
                    ? info.IconLocation.AsSpan(0, commaIdx)
                    : info.IconLocation.AsSpan();
                string iconPath = rawIcon.Trim().Trim('"').ToString();
                if (!string.IsNullOrWhiteSpace(iconPath))
                {
                    if (Core.Services.ShellLinkParser.IsUncPath(iconPath))
                        return iconPath;
                    if (File.Exists(iconPath))
                        return iconPath;
                }
            }

            return shortcutPath;
        }

        private static ImageSource? GetHighResIcon(string filePath, int requestedPx = 128)
        {
            if (string.IsNullOrWhiteSpace(filePath) || Core.Services.ShellLinkParser.IsUncPath(filePath)) return null;
            if (!File.Exists(filePath) && !Directory.Exists(filePath)) return null;

            int bucket = BucketIconSize(requestedPx);
            DateTime writeTime;
            try { writeTime = File.GetLastWriteTimeUtc(filePath); }
            catch { writeTime = DateTime.MinValue; }

            string cacheKey = $"{filePath}|{bucket}";
            if (_iconCache.TryGetValue(cacheKey, out var cached) && cached.Stamp == writeTime)
                return cached.Source;

            ImageSource? loaded = LoadHighResIconUncached(filePath, bucket);
            if (loaded is not null)
            {
                if (_iconCache.Count > 512) _iconCache.Clear();
                _iconCache[cacheKey] = (writeTime, loaded);
            }
            return loaded;
        }

        private static ImageSource? LoadHighResIconUncached(string filePath, int pixelSize)
        {
            string ext = Path.GetExtension(filePath);

            if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                filePath = ResolveShortcutIconTarget(filePath);
                if (Core.Services.ShellLinkParser.IsUncPath(filePath)) return null;
                ext = Path.GetExtension(filePath);
            }

            if (_imageExtensions.Contains(ext))
            {
                try
                {
                    using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    BitmapImage bitmap = new();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelWidth = pixelSize;
                    bitmap.StreamSource = fs;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    return bitmap;
                }
                catch (Exception ex) { LogError($"Native Image Loader Failed: {filePath}", ex); }
            }

            if (ext.Equals(".url", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var urlInfo = Core.Services.ShellLinkParser.ParseUrlFile(filePath);
                    if (!string.IsNullOrEmpty(urlInfo.IconFile))
                    {
                        string iconFile = Environment.ExpandEnvironmentVariables(urlInfo.IconFile);
                        if (Core.Services.ShellLinkParser.IsUncPath(iconFile))
                            return null;
                        if (File.Exists(iconFile))
                        {
                            uint sizeRequest = (uint)((16 << 16) | pixelSize);
                            IntPtr hIconL = IntPtr.Zero;
                            IntPtr hIconS = IntPtr.Zero;
                            try
                            {
                                int res = NativeMethods.SHDefExtractIcon(iconFile, urlInfo.IconIndex, 0, out hIconL, out hIconS, sizeRequest);
                                if (res == 0 && hIconL != IntPtr.Zero)
                                {
                                    ImageSource imgSrc = Imaging.CreateBitmapSourceFromHIcon(hIconL, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                                    imgSrc.Freeze();
                                    return imgSrc;
                                }
                            }
                            finally
                            {
                                if (hIconL != IntPtr.Zero) NativeMethods.DestroyIcon(hIconL);
                                if (hIconS != IntPtr.Zero) NativeMethods.DestroyIcon(hIconS);
                            }
                        }
                    }
                }
                catch { }

                try
                {
                    NativeMethods.SHFILEINFO shinfo = new();
                    IntPtr result = NativeMethods.SHGetFileInfo(filePath, 0, ref shinfo, (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>(), 0x000000100 | 0x000000000);
                    if (result != IntPtr.Zero && shinfo.hIcon != IntPtr.Zero)
                    {
                        ImageSource imgSrc;
                        try
                        {
                            imgSrc = Imaging.CreateBitmapSourceFromHIcon(shinfo.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                            imgSrc.Freeze();
                        }
                        finally
                        {
                            NativeMethods.DestroyIcon(shinfo.hIcon);
                        }
                        return imgSrc;
                    }
                }
                catch { }
                return null;
            }

            try
            {
                Guid iid = new("bcc18b79-ba16-442f-80c4-8a59c30d463b");
                int hr = NativeMethods.SHCreateItemFromParsingName(filePath, IntPtr.Zero, in iid, out NativeMethods.IShellItemImageFactory factory);
                if (hr == 0 && factory is not null)
                {
                    IntPtr hbitmap = IntPtr.Zero;
                    try
                    {
                        try { factory.GetImage(new NativeMethods.NativeSize { Width = pixelSize, Height = pixelSize }, 0x0, out hbitmap); } catch { }
                        if (hbitmap == IntPtr.Zero) { try { factory.GetImage(new NativeMethods.NativeSize { Width = pixelSize, Height = pixelSize }, 0x4, out hbitmap); } catch { } }

                        if (hbitmap != IntPtr.Zero)
                        {
                            ImageSource imgSrc = Imaging.CreateBitmapSourceFromHBitmap(hbitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                            imgSrc.Freeze();
                            return imgSrc;
                        }
                    }
                    finally
                    {
                        if (hbitmap != IntPtr.Zero) NativeMethods.DeleteObject(hbitmap);
                        try { if ((object)factory is System.Runtime.InteropServices.Marshalling.ComObject comObj) comObj.FinalRelease(); } catch { }
                    }
                }
            }
            catch (Exception ex) { LogError($"Shell API Factory Failed: {filePath}", ex); }

            if (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) || ext.Equals(".ico", StringComparison.OrdinalIgnoreCase) || ext.Equals(".dll", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    uint sizeRequest = (uint)((16 << 16) | pixelSize);
                    IntPtr hIconLarge = IntPtr.Zero;
                    IntPtr hIconSmall = IntPtr.Zero;
                    try
                    {
                        int res = NativeMethods.SHDefExtractIcon(filePath, 0, 0, out hIconLarge, out hIconSmall, sizeRequest);
                        if (res == 0 && hIconLarge != IntPtr.Zero)
                        {
                            ImageSource imgSrc = Imaging.CreateBitmapSourceFromHIcon(hIconLarge, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                            imgSrc.Freeze();
                            return imgSrc;
                        }
                    }
                    finally
                    {
                        if (hIconLarge != IntPtr.Zero) NativeMethods.DestroyIcon(hIconLarge);
                        if (hIconSmall != IntPtr.Zero) NativeMethods.DestroyIcon(hIconSmall);
                    }
                }
                catch (Exception ex) { LogError($"Binary Extraction Failed: {filePath}", ex); }
            }
            try { NativeMethods.SHFILEINFO shinfo = new(); IntPtr result = NativeMethods.SHGetFileInfo(filePath, 0, ref shinfo, (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>(), 0x000000100 | 0x000000000); if (result != IntPtr.Zero && shinfo.hIcon != IntPtr.Zero) { ImageSource imgSrc; try { imgSrc = Imaging.CreateBitmapSourceFromHIcon(shinfo.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); imgSrc.Freeze(); } finally { NativeMethods.DestroyIcon(shinfo.hIcon); } return imgSrc; } } catch (Exception ex) { LogError($"Win32 Fallback Failed: {filePath}", ex); }
            return null;
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                string globalConfigPath = Path.Combine(App.ConfigFolder, "global_config.json");
                bool isFirstRun = !File.Exists(globalConfigPath);
                bool showInTaskbar = true;
                GlobalConfig? loadedConfig = null;

                try
                {
                    loadedConfig = await ConfigStore.ReadAsync();
                    showInTaskbar = loadedConfig.ShowTaskbarIcon;
                    _globalGhostMode = loadedConfig.EnableGhostMode;
                    _restoreFilesOnDelete = loadedConfig.RestoreFilesOnDelete;
                    App.PauseMediaOnRollup = loadedConfig.PauseMediaOnRollup;
                    App.LockFences = loadedConfig.LockFences;
                }
                catch { }

                this.ShowInTaskbar = showInTaskbar;
                UpdateLockState(App.LockFences);

                try
                {
                    string fenceDir = Path.GetDirectoryName(_saveFilePath)!;
                    if (Directory.Exists(fenceDir))
                    {
                        foreach (string stale in Directory.GetFiles(fenceDir, "*.json.*.tmp"))
                        {
                            if (File.GetLastWriteTimeUtc(stale) < DateTime.UtcNow.AddMinutes(-5))
                                try { File.Delete(stale); } catch { }
                        }
                    }
                }
                catch (Exception ex) { LogError("SweepStaleTempFiles", ex); }

                await LoadFenceStateAsync();

                if (!File.Exists(_saveFilePath))
                {
                    _expandedLeft = this.Left;
                    _expandedTop = this.Top;
                    _expandedWidth = this.Width;
                    _expandedHeight = this.Height;
                }

                string? initialResolvedMedia = null;
                double? initialResolvedOpacity = null;

                if (loadedConfig is not null)
                {
                    try
                    {
                        var active = Core.Theming.ThemeCatalog.Get(
                            !string.IsNullOrWhiteSpace(loadedConfig.ThemeId) ? loadedConfig.ThemeId : loadedConfig.Theme.ThemeName);

                        bool needsDefaultMedia = isFirstRun || !loadedConfig.FirstRunComplete;
                        string savedMedia = loadedConfig.Theme.BackgroundMediaPath;
                        string resolvedMedia = !string.IsNullOrWhiteSpace(savedMedia)
                            ? (File.Exists(savedMedia) ? savedMedia : (Core.Theming.ThemeCatalog.ResolveLoopPath(active) ?? ""))
                            : (needsDefaultMedia ? (Core.Theming.ThemeCatalog.ResolveLoopPath(active) ?? "") : "");

                        double resolvedOpacity = needsDefaultMedia && active.DefaultMediaOpacity is double dmo && dmo > 0
                            ? dmo
                            : (loadedConfig.Theme.MediaOpacity > 0 ? loadedConfig.Theme.MediaOpacity : (active.DefaultMediaOpacity ?? 0.85));

                        if (needsDefaultMedia)
                        {
                            initialResolvedMedia = resolvedMedia;
                            initialResolvedOpacity = resolvedOpacity;
                        }

                        ApplyTheme(new Core.ThemeSettings
                        {
                            ThemeName = active.Name,
                            PrimaryColor = active.Colors.Primary ?? "",
                            BackgroundColor = active.Colors.Background ?? "",
                            HeaderColor = active.Colors.Header ?? "",
                            FontColor = active.Colors.TextPrimary ?? "",
                            SecondaryFontColor = active.Colors.TextSecondary ?? "",
                            AccentColor = active.Colors.Accent ?? "",
                            BackgroundMediaPath = resolvedMedia,
                            BackgroundArtworkPath = Core.Theming.ThemeCatalog.ResolveArtworkPath(active) ?? "",
                            SurfaceStyle = active.SurfaceStyle ?? "",
                            MediaOpacity = resolvedOpacity,
                            RollUpAnimation = loadedConfig.Theme.RollUpAnimation
                        });
                    }
                    catch { }
                }

                ResolveBodyColor();

                var helper = new WindowInteropHelper(this);
                _cachedHwnd = helper.Handle;
                ApplyRoundedWindowCorners(_cachedHwnd);

                IntPtr exStyle = NativeMethods.GetWindowLongPtr(_cachedHwnd, NativeMethods.GWL_EXSTYLE);
                NativeMethods.SetWindowLongPtr(_cachedHwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle.ToInt64() | NativeMethods.WS_EX_TOOLWINDOW));
                PinToDesktop();

                _hwndSource = HwndSource.FromHwnd(_cachedHwnd);
                if (_hwndSource is not null) { _wndProcHook = new HwndSourceHook(WndProc); _hwndSource.AddHook(_wndProcHook); }

                this.PreviewKeyDown += Window_PreviewKeyDown; this.PreviewMouseDown += Window_PreviewMouseDown;
                IconPanel.MouseRightButtonDown += (_, args) => { if (args.OriginalSource is ScrollViewer || args.OriginalSource is WrapPanel || args.OriginalSource == IconPanel) { ClearSelection(); _isContextMenuOpen = true; HeaderContextMenu.PlacementTarget = IconPanel; HeaderContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint; HeaderContextMenu.IsOpen = true; args.Handled = true; } };

                if (MenuRollUpFence is not null) MenuRollUpFence.IsCheckable = true;

                HeaderContextMenu.Opened += (_, _) =>
                {
                    _isContextMenuOpen = true;
                    if (MenuRollUpFence is not null) MenuRollUpFence.IsChecked = _isRolledUp;
                    if (MenuLockFences is not null) MenuLockFences.IsChecked = _isLocked;
                    UpdateViewMenuCheckmarks();
                };
                HeaderContextMenu.Closed += (_, _) => HandleMenuClosed();

                if (isFirstRun)
                {
                    await ConfigStore.UpdateAsync(c =>
                    {
                        c.FirstRunComplete = true;
                        c.ShowTaskbarIcon = true;
                        c.RestoreFilesOnDelete = true;
                        c.EnableGhostMode = false;
                        if (initialResolvedMedia is not null)
                            c.Theme.BackgroundMediaPath = initialResolvedMedia;
                        if (initialResolvedOpacity is double initOp)
                            c.Theme.MediaOpacity = initOp;
                    });
                    SettingsWindow settings = new(this, true) { Owner = this };
                    settings.ShowDialog();
                }
                if (!this.IsMouseOver) AnimateGhostMode(false);

                ApplyPendingPortal();

                if (!_isDeleted && !_loadFailed && !File.Exists(_saveFilePath))
                {
                    try { await PerformDiskWriteAsync(); }
                    catch (Exception ex) { LogError("InitialFenceWrite", ex); }
                }
            }
            catch (Exception ex)
            {
                LogError("Window_Loaded", ex);
            }
        }

        private unsafe IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // Swallow SC_MINIMIZE so Win+M / Show Desktop doesn't collapse desktop-pinned fences.
            if (msg == NativeMethods.WM_SYSCOMMAND && Core.Services.DesktopShellPinService.IsMinimizeSysCommand(wParam))
            {
                handled = true;
                return IntPtr.Zero;
            }
            if (TaskbarCreatedMessage != 0 && msg == TaskbarCreatedMessage)
            {
                _ = Dispatcher.InvokeAsync(PinToDesktop, DispatcherPriority.Background);
            }
            // Snap only pure move messages (SWP_NOSIZE set), never resize passes.
            if (msg == NativeMethods.WM_WINDOWPOSCHANGING && lParam != IntPtr.Zero && !_isManualDragging)
            {
                NativeMethods.WINDOWPOS* pPos = (NativeMethods.WINDOWPOS*)lParam;
                if ((pPos->flags & NativeMethods.SWP_NOMOVE) == 0 && (pPos->flags & NativeMethods.SWP_NOSIZE) != 0)
                {
                    int snapMargin = 20;
                    int centerX = pPos->x + (pPos->cx / 2);
                    int centerY = pPos->y + (pPos->cy / 2);
                    foreach (var workArea in GetCachedWorkingAreas())
                    {
                        if (!workArea.Contains(centerX, centerY)) continue;

                        if (Math.Abs(pPos->x - workArea.Left) < snapMargin) pPos->x = workArea.Left;
                        else if (Math.Abs((pPos->x + pPos->cx) - workArea.Right) < snapMargin) pPos->x = workArea.Right - pPos->cx;

                        if (Math.Abs(pPos->y - workArea.Top) < snapMargin) pPos->y = workArea.Top;
                        else if (Math.Abs((pPos->y + pPos->cy) - workArea.Bottom) < snapMargin) pPos->y = workArea.Bottom - pPos->cy;
                        break;
                    }
                }
            }
            if (msg == NativeMethods.WM_SETTINGCHANGE && (nint)wParam == NativeMethods.SPI_SETDESKWALLPAPER)
            {
                _ = Dispatcher.InvokeAsync(PinToDesktop, DispatcherPriority.Background);
                if (_colorSource == FenceColorSource.AutoMatch)
                {
                    _ = Dispatcher.InvokeAsync(() => ResolveBodyColor(), DispatcherPriority.Background);
                }
            }
            return IntPtr.Zero;
        }

        protected override void OnStateChanged(EventArgs e)
        {
            base.OnStateChanged(e);
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (HandleFenceShortcuts(e)) { e.Handled = true; return; }

            if (e.OriginalSource is TextBox) return;

            if (e.Key == Key.Delete && _selectedItems.Count > 0) { if (_isPortal) { if (MessageBox.Show("This is a Folder Portal.\n\nDeleting items here will send the actual files on your computer to the Recycle Bin. Are you sure you want to delete?", "Confirm Delete", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return; } foreach (StackPanel selectedPanel in _selectedItems.ToList()) { if (selectedPanel.ToolTip is string path) RemoveFileFromVaultAndList(path); } ClearSelection(); ApplySorting(); SaveFenceState(); e.Handled = true; return; }

            if (!_isLocked &&
                Keyboard.Modifiers == ModifierKeys.Control &&
                e.Key is Key.Up or Key.Down or Key.Left or Key.Right)
            {
                Rect workArea = GetCurrentScreenWorkingAreaLogical();
                this.BeginAnimation(Window.LeftProperty, null);
                this.BeginAnimation(Window.TopProperty, null);
                this.BeginAnimation(Window.WidthProperty, null);
                this.BeginAnimation(Window.HeightProperty, null);
                if (_isRolledUp)
                {
                    _isRolledUp = false;
                    _isTemporarilyRevealed = false;
                    this.Width = _expandedWidth;
                    this.Height = _expandedHeight;
                }
                if (e.Key == Key.Up) this.Top = workArea.Top;
                else if (e.Key == Key.Down) this.Top = workArea.Bottom - this.Height;
                else if (e.Key == Key.Left) this.Left = workArea.Left;
                else if (e.Key == Key.Right) this.Left = workArea.Right - this.Width;

                e.Handled = true;
                DetermineDockState();
                UpdateDockOrientation();
                _expandedLeft = this.Left;
                _expandedTop = this.Top;
                _expandedWidth = this.Width;
                _expandedHeight = this.Height;
                SaveFenceState();
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            Core.Theming.ThemeEngine.ThemeApplied -= OnThemeApplied;
            if (_wndProcHook is not null && _hwndSource is not null)
            {
                try { _hwndSource.RemoveHook(_wndProcHook); } catch (Exception ex) { LogError("RemoveHook", ex); }
                _wndProcHook = null;
                _hwndSource = null;
            }

            ReleaseOwnedResources();
            base.OnClosed(e);
        }

        private void ReleaseOwnedResources()
        {
            if (_resourcesReleased) return;
            _resourcesReleased = true;

            try { _iconLoadCts?.Cancel(); _iconLoadCts?.Dispose(); } catch { }
            _iconLoadCts = null;

            try { _iconSemaphore?.Dispose(); } catch (Exception ex) { LogError("DisposeSemaphore", ex); }
            if (!_isDeleted)
            {
                if (_saveGate.Wait(200))
                {
                    try { _saveGate.Dispose(); } catch (Exception ex) { LogError("DisposeSaveGate", ex); }
                }
            }
            else
            {
                try { _saveGate.Dispose(); } catch { }
            }
            DisposePortalWatcher();

            _portalDebounceTimer?.Stop();
            _rollUpDebounceTimer?.Stop();
            _searchDebounceTimer?.Stop();
            _saveTimer?.Stop();

            foreach (var timer in _tabDragTimers) timer.Stop();
            _tabDragTimers.Clear();

            StopBackgroundMedia();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            _isClosing = true;
            if (_isDeleted || _loadFailed)
            {
                base.OnClosing(e);
                return;
            }

            try
            {
                PerformDiskWriteSynchronous();
            }
            catch (Exception ex)
            {
                LogError("OnClosing", ex);
            }

            base.OnClosing(e);
        }
        private void ClearSelection() { foreach (var item in _selectedItems) item.Background = Brushes.Transparent; _selectedItems.Clear(); }
        private void IconPanel_LostMouseCapture(object sender, MouseEventArgs e) { if (_isDraggingSelectionBox) { _isDraggingSelectionBox = false; SelectionBox.Visibility = Visibility.Collapsed; } }
        private void IconPanel_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) { this.Focus(); if (e.OriginalSource is ScrollViewer || e.OriginalSource is WrapPanel) { ClearSelection(); _selectionStartPoint = e.GetPosition(SelectionCanvas); _isDraggingSelectionBox = true; SelectionBox.Visibility = Visibility.Visible; SelectionBox.Width = 0; SelectionBox.Height = 0; Canvas.SetLeft(SelectionBox, _selectionStartPoint.X); Canvas.SetTop(SelectionBox, _selectionStartPoint.Y); IconPanel.CaptureMouse(); } }
        private void IconPanel_MouseMove(object sender, MouseEventArgs e) { if (_isDraggingSelectionBox) { Point currentPoint = e.GetPosition(SelectionCanvas); double x = Math.Min(currentPoint.X, _selectionStartPoint.X); double y = Math.Min(currentPoint.Y, _selectionStartPoint.Y); double width = Math.Abs(currentPoint.X - _selectionStartPoint.X); double height = Math.Abs(currentPoint.Y - _selectionStartPoint.Y); Canvas.SetLeft(SelectionBox, x); Canvas.SetTop(SelectionBox, y); SelectionBox.Width = width; SelectionBox.Height = height; Rect selectionRect = new(x, y, width, height); foreach (UIElement child in IconPanel.Children) { if (child is StackPanel item) { Point itemPos = item.TranslatePoint(new Point(0, 0), SelectionCanvas); Rect itemRect = new(itemPos, new Size(item.ActualWidth, item.ActualHeight)); if (selectionRect.IntersectsWith(itemRect)) { if (!_selectedItems.Contains(item)) { item.Background = HighlightBrush; _selectedItems.Add(item); } } else if (_selectedItems.Contains(item)) { item.Background = Brushes.Transparent; _selectedItems.Remove(item); } } } } }
        private void IconPanel_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) { if (_isDraggingSelectionBox) { _isDraggingSelectionBox = false; SelectionBox.Visibility = Visibility.Collapsed; IconPanel.ReleaseMouseCapture(); } }
        public void Dispose()
        {
            ReleaseOwnedResources();
            GC.SuppressFinalize(this);
        }
    }
}
