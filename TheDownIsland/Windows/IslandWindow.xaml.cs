using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using TheDownIsland.Infrastructure;
using TheDownIsland.Models;
using TheDownIsland.Services;

namespace TheDownIsland.Windows;

public partial class IslandWindow : Window
{
    private sealed record CommandDef(string Title, string Sub, string Glyph, Func<Task> Run);

    private readonly MainController _c;
    private readonly CultureInfo _ru = CultureInfo.GetCultureInfo("ru-RU");

    // Размеры в логических единицах (до масштабирования).
    private const double CompactW = 224, CompactH = 52, ExpandedW = 460;
    private const double ExpandAnimMs = 220, CollapseAnimMs = 180;
    // Холст окна постоянного размера: максимальная раскрытая вкладка (312) при максимальном
    // масштабе (1.4) + карточка уведомления (84 + 8) + поля по 24. Окно никогда не меняет
    // размер и позицию во время анимации — иначе островок «уезжает» и дёргается.
    private const double MaxScale = 1.4, MaxTabH = 312, NotifReserve = 92, CanvasPad = 48;
    private const double CanvasW = ExpandedW * MaxScale + CanvasPad;                 // 692
    private const double CanvasH = MaxTabH * MaxScale + NotifReserve + CanvasPad + 4; // 580.8 → 581

    // Состояние
    private bool _uiReady;
    private bool _expanded;
    private bool _pinned;
    private bool _hoverIsland;
    private bool _hoverNotif;
    private bool _dragging;
    private bool _dragPending;
    private bool _dragStarted;
    private Point _dragMouseStart;
    private double _dragLeft, _dragTop;
    private double _scale = 1;
    private string _currentTab = "media";
    private bool _tabsUpdating;
    private bool _fullscreenHidden;
    private bool _idleDimmed;

    // Таймеры
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _waveTimer = new() { Interval = TimeSpan.FromMilliseconds(70) };
    private readonly DispatcherTimer _fxTimer = new() { Interval = TimeSpan.FromMilliseconds(110) };
    private readonly DispatcherTimer _expandTimer = new();
    private readonly DispatcherTimer _collapseTimer = new();
    private readonly DispatcherTimer _notifTimer = new();
    private int _clockTicks;

    // Вкладки
    private readonly Dictionary<string, RadioButton> _tabButtons = new();
    private static readonly (string Key, string Glyph, string Tip)[] TabDefs =
    [
        ("media", "\uE8D6", "Медиаплеер"),
        ("dashboard", "\uE80F", "Система и время"),
        ("notes", "\uE70F", "Заметки"),
        ("quick", "\uE945", "Быстрые действия"),
        ("clipboard", "\uE8C8", "Буфер обмена"),
        ("commands", "\uE721", "Команды"),
    ];

    // Уведомления
    private readonly Queue<IslandNotification> _notifQueue = new();
    private IslandNotification? _currentNotif;
    private double _notifHeight;
    private int _notifVersion;
    private string _lastNotifKey = "";
    private DateTime _lastNotifAt = DateTime.MinValue;

    // Медиа-панель
    private ImageBrush? _coverBrush;
    private Border? _mediaCover;
    private TextBlock? _mediaCoverGlyph, _mediaTitle, _mediaArtist, _mediaSource, _mediaPos, _mediaDur;
    private Button? _mediaPlayBtn, _mediaPrevBtn, _mediaNextBtn, _mediaMuteBtn, _mediaDemoBtn;
    private Slider? _mediaSeek, _mediaVol;
    private readonly List<Border> _waveBars = new();
    private bool _updatingMedia, _seeking;

    // Панель состояния
    private TextBlock? _dashTime, _dashDate, _dashBattery, _dashBatterySub, _dashNet, _dashNetSub, _dashCpu, _dashCpuSub, _dashRam, _dashRamSub, _dashFocus, _dashReminder;
    private SystemSnapshot? _lastSnap;

    // Заметки
    private StackPanel? _notesStack;
    private TextBlock? _notesEmpty;
    private TextBox? _noteTitle, _noteText;
    private string? _selectedNoteId;
    private bool _loadingNote;
    private readonly DispatcherTimer _noteSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    // Быстрые действия
    private TextBlock? _quickFocusGlyph, _quickFocusSub, _quickQuietSub, _quickDemoSub;
    private Button? _quickStopFocus;

    // Буфер
    private StackPanel? _clipStack;
    private TextBlock? _clipFooter;

    // Команды
    private TextBox? _commandBox;
    private StackPanel? _commandStack;
    private readonly List<Button> _commandButtons = new();
    private readonly List<CommandDef> _commandDefs = new();
    private int _commandIndex;

    // Фон
    private readonly List<Rectangle> _drops = new();
    private readonly Dictionary<Rectangle, double> _dropSpeed = new();
    private readonly List<(Polyline Line, double BaseY, double Phase, double Amp, double Freq)> _waveLines = new();

    public IslandWindow(MainController controller)
    {
        _c = controller;
        InitializeComponent();
        Width = Math.Ceiling(CanvasW);
        Height = Math.Ceiling(CanvasH);

        _expandTimer.Tick += (_, _) => { _expandTimer.Stop(); if (!_expanded && _hoverIsland && _c.Settings.Current.ExpandOnHover && !_dragging) { _pinned = false; SetExpanded(true, true); } };
        _collapseTimer.Tick += (_, _) => { _collapseTimer.Stop(); if (_expanded && !_pinned && !_hoverIsland && !_hoverNotif && !_dragging) SetExpanded(false, true); };
        _notifTimer.Tick += (_, _) => { _notifTimer.Stop(); DismissNotification(); };
        _clock.Tick += (_, _) => OnClockTick();
        _waveTimer.Tick += (_, _) => UpdateWaveBars();
        _fxTimer.Tick += (_, _) => UpdateFx();
        _noteSaveTimer.Tick += (_, _) => { _noteSaveTimer.Stop(); FlushNote(); };

        IslandBorder.MouseEnter += (_, _) => OnIslandEnter();
        IslandBorder.MouseLeave += (_, _) => OnIslandLeave();
        NotifCard.MouseEnter += (_, _) => { _hoverNotif = true; CancelTimer(_collapseTimer); _notifTimer.Stop(); RestoreIdleVisual(); };
        NotifCard.MouseLeave += (_, _) =>
        {
            _hoverNotif = false;
            if (_currentNotif is not null) StartNotifTimer();
            if (_expanded && !_pinned) ScheduleCollapse();
        };
        CompactView.MouseLeftButtonDown += OnCompactDown;
        CompactView.MouseMove += OnDragMove;
        CompactView.MouseLeftButtonUp += OnCompactUp;
        HeaderGrid.MouseLeftButtonDown += OnHeaderDown;
        HeaderGrid.MouseMove += OnDragMove;
        HeaderGrid.MouseLeftButtonUp += OnDragUp;
        Host.SizeChanged += (_, e) => SyncIslandSize(e.NewSize.Width, e.NewSize.Height);
        IslandBorder.SizeChanged += (_, _) => UpdateClip(IslandBorder.CornerRadius.TopLeft);
        Loaded += OnLoaded;
    }

    public IntPtr EnsureHandle() => new WindowInteropHelper(this).Handle;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_uiReady) return;
        _c.Settings.Changed += OnSettingsChanged;
        _c.Media.Changed += OnMediaOrAudioChanged;
        _c.Audio.Changed += OnMediaOrAudioChanged;
        _c.Clipboard.Changed += OnClipboardChanged;
        _c.Notes.Changed += OnNotesChanged;
        _uiReady = true;
        _lastSnap = _c.SystemInfo.Sample();
        ApplySettings(false);
        SetExpanded(false, false);
        PositionWindow();
        _clock.Start();
        _fxTimer.Start();
        _waveTimer.Start();
    }

    // =====================================================================
    //  Настройки, палитра, размеры
    // =====================================================================

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (Dispatcher.CheckAccess()) ApplySettings(true);
        else Dispatcher.BeginInvoke(new Action(() => ApplySettings(true)));
    }

    private void ApplySettings(bool animateSize)
    {
        var s = _c.Settings.Current;
        _scale = Math.Clamp(s.Scale / 100.0, 0.8, MaxScale);
        IslandScale.ScaleX = _scale;
        IslandScale.ScaleY = _scale;
        Topmost = s.AlwaysOnTop;

        var pal = ThemeManager.BuildIslandPalette(s);
        ApplyPalette(pal, s);
        BuildFx(s, pal);
        UpdateTabs();
        if (!IsTabEnabled(_currentTab)) _currentTab = FirstEnabledTab();
        if (_expanded)
        {
            UpdateTabs();
            BuildBody();
        }
        PositionWindow();
        AnimateToState(animateSize && !s.ReduceMotion);
        RefreshLive();
    }

    private void ApplyPalette(IslandPalette pal, AppSettings s)
    {
        var r = Resources;
        Brush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        r["IslandFg"] = B(pal.Foreground);
        r["IslandMuted"] = B(pal.Muted);
        r["IslandSubtle"] = B(ThemeManager.WithAlpha(pal.Muted, 0.66));
        r["IslandPanel"] = B(pal.Panel);
        r["IslandPanel2"] = B(pal.Panel2);
        r["IslandHover"] = B(ThemeManager.WithAlpha(pal.Foreground, pal.IsDark ? 0.10 : 0.08));
        r["IslandBorder"] = B(pal.Border);
        r["IslandAccent"] = B(pal.Accent);
        r["IslandAccent2"] = B(pal.Accent2);
        r["IslandAccentSoft"] = B(ThemeManager.WithAlpha(pal.Accent, pal.IsDark ? 0.20 : 0.16));
        r["IslandAccentFg"] = B(pal.IsDark ? ThemeManager.Hex("#041817") : ThemeManager.Hex("#06201D"));
        var grad = new LinearGradientBrush(pal.Accent, pal.Accent2, new Point(0, 0), new Point(1, 1));
        grad.Freeze();
        r["IslandAccentGradient"] = grad;
        r["IslandTrack"] = B(ThemeManager.WithAlpha(pal.Foreground, pal.IsDark ? 0.16 : 0.18));
        r["IslandDanger"] = B(pal.Danger);
        r["IslandSuccess"] = B(ThemeManager.Hex("#42D392"));

        IslandBorder.BorderBrush = new SolidColorBrush(s.Outline ? ThemeManager.WithAlpha(pal.Accent, 0.85) : pal.Border);
        _palette = pal;
        _paletteSettings = s;
        TopSheen.Opacity = pal.IsDark ? 1 : 0.35;
        CompactAccentDot.Fill = new SolidColorBrush(pal.Accent);

        double intensity = Math.Clamp(s.BackgroundIntensity / 100.0, 0, 1);
        double decor = pal.IsDark ? 1.0 : 0.7;
        double mgr = decor * (s.BackgroundEffect == "None" ? 0 : intensity * (s.BackgroundEffect switch { "Rain" => 0.14, "Waves" => 0.28, _ => 0.40 }));
        // Обновляем градиент фона капсулы — без эффектов, размывающих прозрачность
        var c1 = ThemeManager.Mix(pal.Background, pal.Accent2, mgr * 0.35);
        var c2 = ThemeManager.Mix(pal.Background, pal.Accent, mgr * 0.2);
        IslandBgGrad1.Color = Color.FromArgb(pal.Background.A, c1.R, c1.G, c1.B);
        IslandBgGrad2.Color = Color.FromArgb(pal.Background.A, c2.R, c2.G, c2.B);
        BodyHost.Background = new SolidColorBrush(pal.Panel);
        BodyHost.BorderBrush = new SolidColorBrush(pal.Border);
        NotifCard.Background = new SolidColorBrush(ThemeManager.WithAlpha(ThemeManager.Mix(pal.Panel, pal.IsDark ? Colors.Black : Colors.White, 0.05), 0.985));
        NotifCard.BorderBrush = new SolidColorBrush(ThemeManager.WithAlpha(pal.Accent, 0.34));
        NotifGlyphBg.Background = new SolidColorBrush(ThemeManager.WithAlpha(pal.Accent, pal.IsDark ? 0.2 : 0.16));
    }

    private IslandPalette? _palette;
    private AppSettings? _paletteSettings;

    private void BuildFx(AppSettings s, IslandPalette pal)
    {
        FxCanvas.Children.Clear();
        _drops.Clear();
        _dropSpeed.Clear();
        _waveLines.Clear();

        if (s.ReduceMotion || s.BackgroundEffect is "None" or "Aurora") return;

        if (s.BackgroundEffect == "Rain")
        {
            var rnd = new Random(1337);
            for (int i = 0; i < 16; i++)
            {
                var color = i % 4 == 0 ? pal.Accent : i % 3 == 0 ? pal.Accent2 : pal.Foreground;
                var drop = new Rectangle
                {
                    Width = 1.6 + rnd.NextDouble() * 0.8,
                    Height = 10 + rnd.NextDouble() * 18,
                    RadiusX = 1, RadiusY = 1,
                    Fill = new SolidColorBrush(color),
                    Opacity = 0.16 + rnd.NextDouble() * 0.22,
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(drop, rnd.NextDouble() * ExpandedW);
                Canvas.SetTop(drop, rnd.NextDouble() * 320);
                _drops.Add(drop);
                _dropSpeed[drop] = 1.1 + rnd.NextDouble() * 1.8;
                FxCanvas.Children.Add(drop);
            }
        }
        else if (s.BackgroundEffect == "Waves")
        {
            var colors = new[] { pal.Accent, pal.Accent2, pal.Muted };
            for (int i = 0; i < 3; i++)
            {
                var line = new Polyline
                {
                    Stroke = new SolidColorBrush(colors[i]),
                    StrokeThickness = 1.3,
                    Opacity = 0.22 + i * 0.08,
                    IsHitTestVisible = false
                };
                _waveLines.Add((line, 282 + i * 13, i * 1.7, 5 + i * 2.5, 0.017 + i * 0.004));
                FxCanvas.Children.Add(line);
            }
            UpdateFx();
        }
    }

    private void UpdateFx()
    {
        if (_palette is null || _paletteSettings is null) return;
        var s = _paletteSettings;
        if (s.ReduceMotion || s.BackgroundEffect is "None" or "Aurora") return;
        double strength = Math.Clamp(s.BackgroundIntensity / 100.0, 0, 1);

        if (s.BackgroundEffect == "Rain")
        {
            if (!_expanded) return;
            foreach (var drop in _drops)
            {
                double top = Canvas.GetTop(drop) + _dropSpeed[drop];
                if (top > 330) top = -30;
                Canvas.SetTop(drop, top);
            }
        }
        else if (s.BackgroundEffect == "Waves")
        {
            double t = Environment.TickCount64 / 1000.0;
            foreach (var (line, baseY, phase, amp, freq) in _waveLines)
            {
                var pts = new PointCollection();
                for (double x = 0; x <= ExpandedW + 20; x += 20)
                {
                    double y = baseY + Math.Sin(x * freq + t * 1.25 + phase) * amp * (0.55 + strength * 0.7);
                    pts.Add(new Point(x, y));
                }
                line.Points = pts;
            }
        }
    }

    private double TabHeight(string key) => key switch
    {
        "media" => 304,
        "dashboard" => 286,
        "notes" => 306,
        "quick" => 294,
        "clipboard" => 302,
        "commands" => 312,
        _ => 300
    };

    private void UpdateClip(double cornerRadius)
    {
        double w = IslandBorder.ActualWidth;
        double h = IslandBorder.ActualHeight;
        if (w <= 0 || h <= 0) { w = CompactW; h = CompactH; }
        double cr = Math.Min(cornerRadius, h / 2);
        IslandBorder.Clip = new System.Windows.Media.RectangleGeometry
        {
            Rect = new System.Windows.Rect(0, 0, w, h),
            RadiusX = cr,
            RadiusY = cr
        };
    }

    private void AnimateToState(bool animate)
    {
        double baseW = _expanded ? ExpandedW : CompactW;
        double baseH = _expanded ? TabHeight(_currentTab) : CompactH;
        double targetW = baseW * _scale, targetH = baseH * _scale;

        double cr = _expanded ? _c.Settings.Current.CornerRadius : 26;
        IslandBorder.CornerRadius = new CornerRadius(cr);
        UpdateClip(cr);
        PinButton.Content = _pinned ? "\uE840" : "\uE718";
        PinButton.ToolTip = _pinned ? "Открепить" : "Закрепить";

        var s = _c.Settings.Current;
        if (!animate || s.ReduceMotion || !_uiReady)
        {
            Host.BeginAnimation(WidthProperty, null);
            Host.BeginAnimation(HeightProperty, null);
            Host.Width = targetW;
            Host.Height = targetH;
            SyncIslandSize(targetW, targetH);
            UpdateClip(cr);
            if (!_expanded) { ExpandedView.Visibility = Visibility.Collapsed; CompactView.Visibility = Visibility.Visible; }
            return;
        }

        // Анимируем только содержимое внутри окна постоянного размера: окно не двигается
        // и не меняет размеры, поэтому раскрытие идёт плавно и симметрично от центра.
        double fromW = Host.ActualWidth > 0.01 ? Host.ActualWidth : targetW;
        double fromH = Host.ActualHeight > 0.01 ? Host.ActualHeight : targetH;
        Host.Width = targetW;
        Host.Height = targetH;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(_expanded ? ExpandAnimMs : CollapseAnimMs);
        Host.BeginAnimation(WidthProperty, new DoubleAnimation(fromW, targetW, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        Host.BeginAnimation(HeightProperty, new DoubleAnimation(fromH, targetH, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }

    private void SetExpanded(bool expand, bool animate)
    {
        bool changed = _expanded != expand;
        _expanded = expand;
        if (expand)
        {
            CancelTimer(_collapseTimer);
            CancelTimer(_expandTimer);
            CompactView.Visibility = Visibility.Collapsed;
            ExpandedView.Visibility = Visibility.Visible;
            if (!IsTabEnabled(_currentTab)) _currentTab = FirstEnabledTab();
            UpdateTabs();
            BuildBody();
        }
        else
        {
            CancelTimer(_expandTimer);
            CancelTimer(_collapseTimer);
            _pinned = false;
        }
        AnimateToState(animate);
        if (!expand)
        {
            // После анимации сворачивания возвращаем компактный вид.
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(animate && !_c.Settings.Current.ReduceMotion ? (_expanded ? ExpandAnimMs : CollapseAnimMs) : 10) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (!_expanded) { ExpandedView.Visibility = Visibility.Collapsed; CompactView.Visibility = Visibility.Visible; }
            };
            timer.Start();
        }
    }

    // =====================================================================
    //  Наведение, закрепление, перетаскивание
    // =====================================================================

    private static void CancelTimer(DispatcherTimer t) => t.Stop();

    private void CancelHoverTimers() { _expandTimer.Stop(); _collapseTimer.Stop(); }

    private void OnIslandEnter()
    {
        _hoverIsland = true;
        CancelTimer(_collapseTimer);
        RestoreIdleVisual();
        if (!_expanded && _c.Settings.Current.ExpandOnHover && !_dragging)
        {
            _expandTimer.Stop();
            _expandTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(0, _c.Settings.Current.HoverDelayMs));
            _expandTimer.Start();
        }
    }

    private void OnIslandLeave()
    {
        _hoverIsland = false;
        CancelTimer(_expandTimer);
        if (_expanded && !_pinned && !_dragging) ScheduleCollapse();
    }

    private void ScheduleCollapse()
    {
        _collapseTimer.Stop();
        _collapseTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(100, _c.Settings.Current.AutoCollapseMs));
        _collapseTimer.Start();
    }

    private void RestoreIdleVisual()
    {
        if (_idleDimmed && !_fullscreenHidden)
        {
            _idleDimmed = false;
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
        }
    }

    private void BeginDrag(MouseButtonEventArgs e)
    {
        _dragPending = true;
        _dragStarted = false;
        _dragLeft = Left;
        _dragTop = Top;
        _dragMouseStart = ToScreenDip(e);
    }

    private Point ToScreenDip(MouseEventArgs e)
    {
        var p = PointToScreen(e.GetPosition(this));
        var dpi = VisualTreeHelper.GetDpi(this);
        return new Point(p.X / dpi.DpiScaleX, p.Y / dpi.DpiScaleY);
    }

    private void OnHeaderDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
        BeginDrag(e);
        HeaderGrid.CaptureMouse();
        e.Handled = true;
    }

    private void OnCompactDown(object sender, MouseButtonEventArgs e)
    {
        BeginDrag(e);
        CompactView.CaptureMouse();
        e.Handled = true;
    }

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if (!_dragPending) return;
        if (e.LeftButton != MouseButtonState.Pressed) { EndDrag(false); return; }
        var p = ToScreenDip(e);
        double dx = p.X - _dragMouseStart.X, dy = p.Y - _dragMouseStart.Y;
        if (!_dragStarted && Math.Abs(dx) + Math.Abs(dy) < 5) return;
        if (!_dragStarted)
        {
            _dragStarted = true;
            _dragging = true;
            CancelHoverTimers();
            Cursor = Cursors.SizeAll;
        }
        // Окно имеет постоянный размер, поэтому ограничиваем перетаскивание по видимой
        // области островка (Host), а не по всему прозрачному холсту.
        double cw = Host.ActualWidth, ch = Host.ActualHeight;
        double halfWin = ActualWidth / 2.0;
        double minLeft = SystemParameters.VirtualScreenLeft - cw + 80 - halfWin + cw / 2.0;
        double maxLeft = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 80 - halfWin + cw / 2.0;
        double maxTop = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - ch - 4;
        Left = Math.Clamp(_dragLeft + dx, minLeft, maxLeft);
        Top = Math.Clamp(_dragTop + dy, SystemParameters.VirtualScreenTop, maxTop);
    }

    private void EndDrag(bool save)
    {
        _dragPending = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (_dragStarted && save) SaveDragPosition();
        _dragStarted = false;
        _dragging = false;
        Cursor = Cursors.Arrow;
    }

    private void OnCompactUp(object sender, MouseButtonEventArgs e)
    {
        bool wasDrag = _dragStarted;
        EndDrag(true);
        e.Handled = true;
        if (!wasDrag) HandleCompactClick();
    }

    private void OnDragUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragPending) return;
        EndDrag(true);
        e.Handled = true;
    }

    private void SaveDragPosition()
    {
        var s = _c.Settings.Current;
        var wa = SystemParameters.WorkArea;
        double center = Left + ActualWidth / 2.0;
        double ox = s.Dock switch
        {
            "Left" => center - (wa.Left + 24),
            "Right" => (wa.Right - 24) - center,
            _ => center - (wa.Left + wa.Width / 2.0)
        };
        ox = Math.Clamp(ox, -wa.Width / 2, wa.Width / 2);
        double oy = Math.Clamp(Top - wa.Top, 2, 500);
        _c.Settings.Set(x => { x.OffsetX = ox; x.OffsetY = oy; }, "drag");
    }

    private void HandleCompactClick()
    {
        var s = _c.Settings.Current;
        if (_expanded)
        {
            if (!_pinned) { _pinned = true; CancelHoverTimers(); AnimateToState(false); }
            else { _pinned = false; SetExpanded(false, true); }
            return;
        }
        if (s.ClickAction == "OpenCenter") { _c.ShowCenter(); return; }
        _pinned = true;
        CancelHoverTimers();
        SetExpanded(true, true);
    }

    private static bool IsInsideButton(DependencyObject? source)
    {
        while (source is not null && source is not Window)
        {
            if (source is ButtonBase) return true;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    private void PositionWindow()
    {
        if (!_uiReady) return;
        var wa = SystemParameters.WorkArea;
        var s = _c.Settings.Current;
        double anchor = s.Dock switch
        {
            "Left" => wa.Left + 24 + s.OffsetX,
            "Right" => wa.Right - 24 + s.OffsetX,
            _ => wa.Left + wa.Width / 2.0 + s.OffsetX
        };
        double targetLeft = anchor - Width / 2.0;
        targetLeft = Math.Clamp(targetLeft, wa.Left - Width / 2 + 90, wa.Right - Width / 2 - 90);
        Left = targetLeft;
        Top = wa.Top + s.OffsetY;
    }

    /// <summary>Подгоняет рамку островка под текущий (в т.ч. анимируемый) размер Host. Размеры окна не трогаем.</summary>
    private void SyncIslandSize(double hostW, double hostH)
    {
        if (!_uiReady || _scale <= 0 || hostW <= 0.01 || hostH <= 0.01) return;
        IslandBorder.Width = hostW / _scale;
        IslandBorder.Height = hostH / _scale;
    }

    // =====================================================================
    //  Публичные действия
    // =====================================================================

    public void ShowTab(string tab)
    {
        if (!IsTabEnabled(tab)) tab = FirstEnabledTab();
        _pinned = true;
        CancelHoverTimers();
        SelectTab(tab, rebuild: false);
        if (!_expanded)
        {
            SetExpanded(true, true);
        }
        else
        {
            BuildBody();
            AnimateToState(!_c.Settings.Current.ReduceMotion);
        }
        if (tab == "commands") Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(FocusCommandSearch));
    }

    public void OpenCommands() => ShowTab("commands");

    public void TogglePinned()
    {
        if (_expanded && _pinned)
        {
            _pinned = false;
            SetExpanded(false, true);
            return;
        }
        _pinned = true;
        CancelHoverTimers();
        if (!IsTabEnabled(_currentTab)) _currentTab = FirstEnabledTab();
        if (!_expanded) SetExpanded(true, true);
        else { UpdateTabs(); AnimateToState(!_c.Settings.Current.ReduceMotion); }
        Activate();
        if (_currentTab == "commands") Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(FocusCommandSearch));
    }

    public void PulseShow()
    {
        if (!_expanded)
        {
            _pinned = false;
            SetExpanded(true, true);
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2200) };
            t.Tick += (_, _) => { t.Stop(); if (!_pinned && !_hoverIsland && !_hoverNotif) SetExpanded(false, true); };
            t.Start();
        }
        Activate();
    }

    public void PlayStartupAnimation()
    {
        if (_c.Settings.Current.ReduceMotion) return;
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(520))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        });
        Opacity = 1;
        var tt = new TranslateTransform(0, 0);
        Host.RenderTransform = tt;
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-12, 0, TimeSpan.FromMilliseconds(560))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        });
    }

    public void FocusNoteEditor()
    {
        if (_currentTab != "notes") ShowTab("notes");
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            Activate();
            _noteText?.Focus();
            if (_noteText is not null) _noteText.CaretIndex = _noteText.Text.Length;
        }));
    }

    public void FocusCommandSearch()
    {
        Activate();
        _commandBox?.Focus();
    }

    public void CloseForShutdown()
    {
        _clock.Stop(); _waveTimer.Stop(); _fxTimer.Stop(); _noteSaveTimer.Stop();
        _expandTimer.Stop(); _collapseTimer.Stop(); _notifTimer.Stop();
        FlushNote();
        try { Close(); } catch { }
    }

    // =====================================================================
    //  Вкладки
    // =====================================================================

    private void BuildTabs()
    {
        TabStrip.Children.Clear();
        _tabButtons.Clear();
        foreach (var (key, glyph, tip) in TabDefs)
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("IslandTab"),
                GroupName = "IslandTabs",
                Content = glyph,
                ToolTip = tip,
                Tag = key,
                Margin = new Thickness(2, 0, 2, 0)
            };
            rb.Checked += Tab_Checked;
            _tabButtons[key] = rb;
            TabStrip.Children.Add(rb);
        }
    }

    private bool IsTabEnabled(string key)
    {
        var s = _c.Settings.Current;
        return key switch
        {
            "media" => s.ModuleMedia,
            "dashboard" => s.ModuleDashboard,
            "notes" => s.ModuleNotes,
            "quick" => s.ModuleQuick,
            "clipboard" => s.ModuleClipboard,
            "commands" => s.ModuleCommands,
            _ => false
        };
    }

    private string FirstEnabledTab()
    {
        foreach (var (key, _, _) in TabDefs) if (IsTabEnabled(key)) return key;
        return "commands";
    }

    private void UpdateTabs()
    {
        _tabsUpdating = true;
        try
        {
            foreach (var kv in _tabButtons)
            {
                kv.Value.Visibility = IsTabEnabled(kv.Key) ? Visibility.Visible : Visibility.Collapsed;
                kv.Value.IsChecked = kv.Key == _currentTab;
            }
        }
        finally { _tabsUpdating = false; }
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (_tabsUpdating || !_expanded) return;
        if (sender is RadioButton rb && rb.Tag is string key && key != _currentTab)
        {
            SelectTab(key, rebuild: true);
            if (key == "commands") Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(FocusCommandSearch));
        }
    }

    private void SelectTab(string key, bool rebuild)
    {
        if (!IsTabEnabled(key)) key = FirstEnabledTab();
        _currentTab = key;
        _tabsUpdating = true;
        foreach (var kv in _tabButtons) kv.Value.IsChecked = kv.Key == key;
        _tabsUpdating = false;
        if (rebuild && _expanded)
        {
            FlushNote();
            BuildBody();
            AnimateToState(!_c.Settings.Current.ReduceMotion);
        }
    }

    private void Pin_Click(object sender, RoutedEventArgs e) => TogglePinned();

    private void BuildBody()
    {
        FlushNote();
        _waveBars.Clear();
        _coverBrush = null;
        _mediaCover = null; _mediaCoverGlyph = null; _mediaTitle = null; _mediaArtist = null; _mediaSource = null; _mediaPos = null; _mediaDur = null;
        _mediaPlayBtn = null; _mediaPrevBtn = null; _mediaNextBtn = null; _mediaMuteBtn = null; _mediaDemoBtn = null;
        _mediaSeek = null; _mediaVol = null;
        _dashTime = null; _dashDate = null; _dashBattery = null; _dashBatterySub = null; _dashNet = null; _dashNetSub = null; _dashCpu = null; _dashCpuSub = null; _dashRam = null; _dashRamSub = null; _dashFocus = null; _dashReminder = null;
        _notesStack = null; _notesEmpty = null; _noteTitle = null; _noteText = null;
        _quickFocusGlyph = null; _quickFocusSub = null; _quickQuietSub = null; _quickDemoSub = null; _quickStopFocus = null;
        _clipStack = null; _clipFooter = null;
        _commandBox = null; _commandStack = null; _commandButtons.Clear(); _commandDefs.Clear();

        UIElement content = _currentTab switch
        {
            "media" => BuildMediaPanel(),
            "dashboard" => BuildDashboardPanel(),
            "notes" => BuildNotesPanel(),
            "quick" => BuildQuickPanel(),
            "clipboard" => BuildClipboardPanel(),
            _ => BuildCommandsPanel()
        };
        BodyContent.Content = content;
        RefreshLive();
    }

    // =====================================================================
    //  Медиа-панель
    // =====================================================================

    private UIElement BuildMediaPanel()
    {
        var root = new Grid { Margin = new Thickness(12, 10, 12, 12) };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(66) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Обложка и подписи
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(66) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var cover = new Border { Width = 62, Height = 62, CornerRadius = new CornerRadius(14), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
        cover.SetResourceReference(Border.BackgroundProperty, "IslandPanel2");
        var coverGrid = new Grid();
        _mediaCoverGlyph = GlyphText("\uE8D6", 22, "IslandMuted");
        coverGrid.Children.Add(_mediaCoverGlyph);
        cover.Child = coverGrid;
        _mediaCover = cover;
        top.Children.Add(cover);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 8, 0) };
        _mediaTitle = Text("Ничего не играет", 14.5, "IslandFg", FontWeights.SemiBold, trim: true);
        _mediaArtist = Text("Включите музыку в любом плеере", 11.5, "IslandMuted", trim: true);
        _mediaArtist.Margin = new Thickness(0, 3, 0, 0);
        _mediaSource = Text("", 9.5, "IslandSubtle", trim: true);
        _mediaSource.Margin = new Thickness(0, 3, 0, 0);
        info.Children.Add(_mediaTitle); info.Children.Add(_mediaArtist); info.Children.Add(_mediaSource);
        Grid.SetColumn(info, 1);
        top.Children.Add(info);

        // Эквалайзер
        var waveBox = new Grid { Width = 54, Height = 26, VerticalAlignment = VerticalAlignment.Center };
        var bars = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < 5; i++)
        {
            var bar = new Border { Width = 3.2, Height = 5, CornerRadius = new CornerRadius(1.6), Margin = new Thickness(2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            bar.SetResourceReference(Border.BackgroundProperty, "IslandAccent");
            _waveBars.Add(bar);
            bars.Children.Add(bar);
        }
        waveBox.Children.Add(bars);
        Grid.SetColumn(waveBox, 2);
        top.Children.Add(waveBox);
        root.Children.Add(top);

        // Прогресс
        var progress = new Grid { Margin = new Thickness(0, 8, 0, 2) };
        progress.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        progress.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        progress.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        _mediaPos = Text("0:00", 9.5, "IslandSubtle");
        _mediaPos.VerticalAlignment = VerticalAlignment.Center;
        _mediaSeek = new Slider { Style = (Style)FindResource("IslandSlider"), Minimum = 0, Maximum = 1000, SmallChange = 10, LargeChange = 80, IsMoveToPointEnabled = true, Margin = new Thickness(4, 0, 4, 0) };
        _mediaSeek.PreviewMouseLeftButtonDown += (_, _) => { _seeking = true; };
        _mediaSeek.PreviewMouseLeftButtonUp += (_, _) => { _seeking = false; SeekFromIslandSlider(); };
        _mediaSeek.ValueChanged += (_, e) =>
        {
            if (_seeking)
            {
                var m = _c.Media;
                if (_mediaPos is not null) _mediaPos.Text = FormatTime(TimeSpan.FromSeconds(m.Duration.TotalSeconds * e.NewValue / 1000.0));
            }
        };
        _mediaDur = Text("0:00", 9.5, "IslandSubtle", horizontal: HorizontalAlignment.Right);
        _mediaDur.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_mediaSeek, 1); Grid.SetColumn(_mediaDur, 2);
        progress.Children.Add(_mediaPos); progress.Children.Add(_mediaSeek); progress.Children.Add(_mediaDur);
        Grid.SetRow(progress, 1);
        root.Children.Add(progress);

        // Управление
        var controls = new Grid { Margin = new Thickness(0, 8, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var volume = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _mediaMuteBtn = IconButton("\uE767", "Звук", OnMediaMute);
        _mediaVol = new Slider { Style = (Style)FindResource("IslandSlider"), Width = 62, Minimum = 0, Maximum = 100, SmallChange = 5, LargeChange = 10, Margin = new Thickness(2, 0, 0, 0) };
        _mediaVol.ValueChanged += (_, e) => { if (!_updatingMedia) _c.Audio.SetVolume(e.NewValue / 100.0); };
        volume.Children.Add(_mediaMuteBtn); volume.Children.Add(_mediaVol);
        controls.Children.Add(volume);

        var transport = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _mediaPrevBtn = IconButton("\uE892", "Предыдущий трек", async (_, _) => await _c.Media.PreviousAsync());
        _mediaPlayBtn = new Button { Style = (Style)FindResource("IslandIconBtn"), Width = 38, Height = 38, FontSize = 14, Content = "\uE768", Margin = new Thickness(5, 0, 5, 0), ToolTip = "Воспроизведение / пауза" };
        _mediaPlayBtn.SetResourceReference(Button.ForegroundProperty, "IslandAccentFg");
        // Для акцентной кнопки используем отдельный шаблон с градиентом.
        _mediaPlayBtn.Template = AccentCircleTemplate();
        _mediaPlayBtn.Click += async (_, _) => await _c.Media.TogglePlayPauseAsync();
        _mediaNextBtn = IconButton("\uE893", "Следующий трек", async (_, _) => await _c.Media.NextAsync());
        transport.Children.Add(_mediaPrevBtn); transport.Children.Add(_mediaPlayBtn); transport.Children.Add(_mediaNextBtn);
        Grid.SetColumn(transport, 1);
        controls.Children.Add(transport);

        var demoWrap = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        _mediaDemoBtn = SoftButton("Демо", "Включить или выключить демо-режим", () =>
        {
            _c.Settings.Set(s => s.MediaDemoMode = !s.MediaDemoMode, nameof(AppSettings.MediaDemoMode));
            return Task.CompletedTask;
        });
        _mediaDemoBtn.Padding = new Thickness(9, 5, 9, 5);
        _mediaDemoBtn.FontSize = 10.5;
        demoWrap.Children.Add(_mediaDemoBtn);
        Grid.SetColumn(demoWrap, 2);
        controls.Children.Add(demoWrap);

        Grid.SetRow(controls, 2);
        root.Children.Add(controls);
        return root;
    }

    private static ControlTemplate AccentCircleTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border), "Bd");
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(19));
        border.SetResourceReference(Border.BackgroundProperty, "IslandAccentGradient");
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        template.VisualTree = border;
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.86, "Bd"));
        template.Triggers.Add(hover);
        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(UIElement.OpacityProperty, 0.68, "Bd"));
        template.Triggers.Add(pressed);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.35, "Bd"));
        template.Triggers.Add(disabled);
        return template;
    }

    private void OnMediaMute(object? sender, RoutedEventArgs e) => _c.Audio.ToggleMute();

    private async void SeekFromIslandSlider()
    {
        var m = _c.Media;
        if (_mediaSeek is null || m.Duration.TotalSeconds <= 0) return;
        await m.SeekAsync(TimeSpan.FromSeconds(m.Duration.TotalSeconds * _mediaSeek.Value / 1000.0));
    }

    private void UpdateMediaPanel()
    {
        if (_mediaTitle is null) return;
        var m = _c.Media;
        var a = _c.Audio;
        bool has = m.HasSession && !string.IsNullOrWhiteSpace(m.Title);
        _updatingMedia = true;
        try
        {
            _mediaTitle.Text = has ? m.Title : "Ничего не играет";
            _mediaArtist!.Text = has ? (string.IsNullOrWhiteSpace(m.Artist) ? "Неизвестный исполнитель" : m.Artist) : "Включите трек в любом плеере";
            _mediaSource!.Text = has
                ? (m.DemoMode ? "Демо-режим · " + m.Album : (string.IsNullOrWhiteSpace(m.SourceApp) ? "" : m.SourceApp + (string.IsNullOrWhiteSpace(m.Album) ? "" : " · " + m.Album)))
                : "Нет активной медиасессии";

            if (has && m.Cover is not null)
            {
                _coverBrush ??= new ImageBrush { Stretch = Stretch.UniformToFill };
                _coverBrush.ImageSource = m.Cover;
                if (_mediaCover is not null) _mediaCover.Background = _coverBrush;
                if (_mediaCoverGlyph is not null) _mediaCoverGlyph.Visibility = Visibility.Collapsed;
            }
            else
            {
                if (_mediaCover is not null) _mediaCover.SetResourceReference(Border.BackgroundProperty, "IslandPanel2");
                if (_mediaCoverGlyph is not null) { _mediaCoverGlyph.Visibility = Visibility.Visible; _mediaCoverGlyph.Text = "\uE8D6"; }
            }

            _mediaPlayBtn!.Content = m.IsPlaying ? "\uE769" : "\uE768";
            _mediaPlayBtn.IsEnabled = has;
            _mediaPrevBtn!.IsEnabled = has;
            _mediaNextBtn!.IsEnabled = has;
            _mediaSeek!.IsEnabled = has && m.Duration.TotalSeconds > 0;
            _mediaPos!.Text = FormatTime(m.Position);
            _mediaDur!.Text = has ? FormatTime(m.Duration) : "0:00";
            if (!_seeking)
                _mediaSeek.Value = has && m.Duration.TotalSeconds > 0 ? Math.Clamp(m.Position.TotalSeconds / m.Duration.TotalSeconds * 1000.0, 0, 1000) : 0;

            _mediaVol!.IsEnabled = a.Available;
            _mediaMuteBtn!.IsEnabled = a.Available;
            _mediaVol.Value = Math.Round(a.Volume * 100);
            _mediaMuteBtn.Content = (a.Muted || a.Volume <= 0.001) ? "\uE74F" : "\uE767";
            _mediaDemoBtn!.Content = m.DemoMode ? "Стоп демо" : "Демо";
        }
        finally { _updatingMedia = false; }
    }

    private void UpdateWaveBars()
    {
        if (_waveBars.Count == 0) return;
        var m = _c.Media;
        var s = _c.Settings.Current;
        bool active = _expanded && _currentTab == "media" && m.IsPlaying && m.HasSession && s.MusicWaveform && !s.ReduceMotion;
        double t = Environment.TickCount64 / 1000.0;
        double sens = s.WaveSensitivity switch { 0 => 0.55, 2 => 1.45, _ => 1.0 };
        for (int i = 0; i < _waveBars.Count; i++)
        {
            double h;
            if (active)
            {
                double a = Math.Abs(Math.Sin(t * (4.2 + i * 0.55) + i * 1.3));
                double b = Math.Abs(Math.Sin(t * (2.1 + i * 0.23) + i * 0.7));
                h = 3.5 + (a * 0.65 + b * 0.35) * 19 * sens;
            }
            else
            {
                h = 4 + (i % 2 == 0 ? 1.5 : 0);
            }
            _waveBars[i].Height = Math.Clamp(h, 3, 24);
        }
    }

    private static string FormatTime(TimeSpan t)
    {
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}";
        return $"{Math.Max(0, (int)t.TotalMinutes)}:{Math.Max(0, t.Seconds):00}";
    }

    // =====================================================================
    //  Панель состояния
    // =====================================================================

    private UIElement BuildDashboardPanel()
    {
        var root = new Grid { Margin = new Thickness(14, 6, 14, 12) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var clock = new StackPanel();
        _dashTime = Text("12:00", 34, "IslandFg", FontWeights.SemiBold, display: true);
        _dashDate = Text("", 11.5, "IslandMuted");
        clock.Children.Add(_dashTime); clock.Children.Add(_dashDate);
        head.Children.Add(clock);
        var netBadge = new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(11, 6, 11, 6), VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1) };
        netBadge.SetResourceReference(Border.BackgroundProperty, "IslandAccentSoft");
        netBadge.SetResourceReference(Border.BorderBrushProperty, "IslandBorder");
        var badgeText = Text("СИСТЕМА ОНЛАЙН", 9, "IslandAccent", FontWeights.SemiBold);
        netBadge.Child = badgeText;
        Grid.SetColumn(netBadge, 1);
        head.Children.Add(netBadge);
        root.Children.Add(head);

        // Карточки показателей
        var cards = new UniformGrid { Columns = 4, Margin = new Thickness(0, 10, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Border Card(string title, out TextBlock value, out TextBlock sub, string glyph)
        {
            var b = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(9, 8, 8, 8), Margin = new Thickness(0, 0, 6, 0) };
            b.SetResourceReference(Border.BackgroundProperty, "IslandPanel2");
            b.SetResourceReference(Border.BorderBrushProperty, "IslandBorder");
            b.BorderThickness = new Thickness(1);
            var sp = new StackPanel();
            var caption = new StackPanel { Orientation = Orientation.Horizontal };
            var g = GlyphText(glyph, 10, "IslandAccent");
            g.Margin = new Thickness(0, 0, 4, 0);
            caption.Children.Add(g);
            caption.Children.Add(Text(title, 8, "IslandSubtle", FontWeights.SemiBold));
            value = Text("—", 15, "IslandFg", FontWeights.SemiBold, margin: new Thickness(0, 4, 0, 1));
            sub = Text("", 9, "IslandMuted", trim: true);
            sp.Children.Add(caption); sp.Children.Add(value); sp.Children.Add(sub);
            b.Child = sp;
            return b;
        }
        cards.Children.Add(Card("БАТАРЕЯ", out _dashBattery, out _dashBatterySub, "\uE83F"));
        cards.Children.Add(Card("СЕТЬ", out _dashNet, out _dashNetSub, "\uE701"));
        cards.Children.Add(Card("ЦП", out _dashCpu, out _dashCpuSub, "\uE9D9"));
        cards.Children.Add(Card("ПАМЯТЬ", out _dashRam, out _dashRamSub, "\uE964"));
        Grid.SetRow(cards, 1);
        root.Children.Add(cards);

        // Фокус и напоминание
        var foot = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        _dashFocus = Text("Фокус не запущен", 10.5, "IslandMuted", trim: true);
        _dashReminder = Text("Напоминаний нет", 10.5, "IslandMuted", trim: true, margin: new Thickness(0, 3, 0, 0));
        foot.Children.Add(_dashFocus); foot.Children.Add(_dashReminder);
        Grid.SetRow(foot, 2);
        root.Children.Add(foot);
        return root;
    }

    private void UpdateDashboard()
    {
        if (_dashTime is null) return;
        var now = DateTime.Now;
        _dashTime.Text = now.ToString("HH:mm");
        _dashDate!.Text = now.ToString("dddd, d MMMM", _ru);
        var snap = _lastSnap;
        if (snap is not null)
        {
            if (snap.BatteryPresent && snap.BatteryPercent is int bp)
            {
                _dashBattery!.Text = bp + "%";
                _dashBatterySub!.Text = snap.BatteryCharging ? "заряжается" : "от батареи";
            }
            else { _dashBattery!.Text = "—"; _dashBatterySub!.Text = "нет батареи"; }
            _dashNet!.Text = snap.NetworkConnected ? "Онлайн" : "Офлайн";
            _dashNetSub!.Text = snap.NetworkConnected ? Shorten(snap.NetworkName.Replace("Wi-Fi · ", "").Replace("Ethernet · ", ""), 13) : "нет подключения";
            _dashCpu!.Text = $"{snap.CpuPercent:0}%";
            _dashCpuSub!.Text = "нагрузка";
            _dashRam!.Text = $"{snap.RamPercent:0}%";
            _dashRamSub!.Text = $"{snap.RamUsedGb:0.0} из {snap.RamTotalGb:0.0} ГБ";
        }
        var f = _c.Focus;
        _dashFocus!.Text = f.Running
            ? $"Фокус · {FocusService.Format(f.RemainingSeconds)}" + (f.Paused ? " (пауза)" : "") + (f.AutoQuiet ? " · тихий режим" : "")
            : "Фокус не запущен";
        var next = _c.Reminders.NextUpcoming();
        _dashReminder!.Text = next is null ? "Напоминаний нет" : $"Далее: {Shorten(next.Title, 22)} · {next.Due:dd.MM HH:mm}";
    }

    // =====================================================================
    //  Заметки
    // =====================================================================

    private UIElement BuildNotesPanel()
    {
        var root = new Grid { Margin = new Thickness(10, 8, 10, 10) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(136) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var left = new Grid();
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var addBtn = SoftButton("+  Новая заметка", "Создать заметку", () =>
        {
            FlushNote();
            var n = _c.Notes.Create("Новая заметка", "");
            _selectedNoteId = n.Id;
            RebuildNotesList();
            LoadSelectedNote();
            _noteText?.Focus();
            return Task.CompletedTask;
        });
        addBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        addBtn.Margin = new Thickness(0, 0, 0, 7);
        left.Children.Add(addBtn);

        var scroll = new ScrollViewer { Style = (Style)FindResource("IslandScroll") };
        var stackHolder = new Grid();
        _notesStack = new StackPanel();
        _notesEmpty = Text("Заметок пока нет", 10.5, "IslandSubtle");
        _notesEmpty.Margin = new Thickness(4, 8, 0, 0);
        _notesEmpty.HorizontalAlignment = HorizontalAlignment.Center;
        stackHolder.Children.Add(_notesStack);
        stackHolder.Children.Add(_notesEmpty);
        scroll.Content = stackHolder;
        Grid.SetRow(scroll, 1);
        left.Children.Add(scroll);
        root.Children.Add(left);

        // Редактор
        var right = new Grid();
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var titleRow = new Grid();
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _noteTitle = new TextBox { Style = (Style)FindResource("IslandTextBox"), FontWeight = FontWeights.SemiBold, FontSize = 12.5, Margin = new Thickness(0, 0, 4, 0) };
        _noteTitle.TextChanged += NoteField_Changed;
        titleRow.Children.Add(_noteTitle);
        var del = IconButton("\uE74D", "Удалить заметку", (_, _) =>
        {
            if (_selectedNoteId is null) return;
            _noteSaveTimer.Stop();
            var id = _selectedNoteId;
            _selectedNoteId = null;
            _loadingNote = true;
            if (_noteTitle is not null) _noteTitle.Text = "";
            if (_noteText is not null) _noteText.Text = "";
            _loadingNote = false;
            _c.Notes.Delete(id);
            SelectFirstNote();
        });
        del.SetResourceReference(Control.ForegroundProperty, "IslandDanger");
        Grid.SetColumn(del, 1);
        titleRow.Children.Add(del);
        right.Children.Add(titleRow);

        _noteText = new TextBox
        {
            Style = (Style)FindResource("IslandTextBox"),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 7, 0, 0),
            FontSize = 11.5
        };
        _noteText.TextChanged += NoteField_Changed;
        Grid.SetRow(_noteText, 1);
        right.Children.Add(_noteText);
        Grid.SetColumn(right, 2);
        root.Children.Add(right);

        // Выбор текущей заметки
        if (_selectedNoteId is null || _c.Notes.Notes.All(n => n.Id != _selectedNoteId))
            _selectedNoteId = _c.Notes.Notes.FirstOrDefault()?.Id;

        RebuildNotesList();
        LoadSelectedNote();
        return root;
    }

    private void RebuildNotesList()
    {
        if (_notesStack is null) return;
        _notesStack.Children.Clear();
        var notes = _c.Notes.Notes;
        if (_notesEmpty is not null) _notesEmpty.Visibility = notes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var n in notes)
        {
            bool selected = n.Id == _selectedNoteId;
            var title = string.IsNullOrWhiteSpace(n.Title) ? "Без названия" : n.Title.Trim();
            var preview = string.IsNullOrWhiteSpace(n.Text) ? "Пустая заметка" : n.Text.Replace("\r", "").Replace("\n", " ").Trim();
            var btn = SoftButton(title, preview, () =>
            {
                if (_selectedNoteId == n.Id) return Task.CompletedTask;
                FlushNote();
                _selectedNoteId = n.Id;
                RebuildNotesList();
                LoadSelectedNote();
                return Task.CompletedTask;
            });
            btn.HorizontalAlignment = HorizontalAlignment.Stretch;
            btn.HorizontalContentAlignment = HorizontalAlignment.Left;
            btn.Padding = new Thickness(9, 7, 9, 7);
            btn.Margin = new Thickness(0, 0, 0, 5);
            btn.BorderThickness = new Thickness(selected ? 1.4 : 1);
            btn.SetResourceReference(Control.BorderBrushProperty, selected ? "IslandAccent" : "IslandBorder");
            btn.SetResourceReference(Control.BackgroundProperty, selected ? "IslandAccentSoft" : "IslandPanel2");
            var sp = new StackPanel();
            sp.Children.Add(Text(title, 11, "IslandFg", FontWeights.SemiBold, trim: true));
            var pv = Text(preview, 9.5, "IslandMuted", trim: true);
            pv.Margin = new Thickness(0, 2, 0, 0);
            sp.Children.Add(pv);
            btn.Content = sp;
            _notesStack.Children.Add(btn);
        }
    }

    private void SelectFirstNote()
    {
        _selectedNoteId = _c.Notes.Notes.FirstOrDefault()?.Id;
        RebuildNotesList();
        LoadSelectedNote();
    }

    private NoteItem? SelectedNote =>
        _selectedNoteId is null ? null : _c.Notes.Notes.FirstOrDefault(n => n.Id == _selectedNoteId);

    private void LoadSelectedNote()
    {
        if (_noteTitle is null || _noteText is null) return;
        var n = SelectedNote;
        _loadingNote = true;
        try
        {
            _noteTitle.Text = n?.Title ?? "";
            _noteText.Text = n?.Text ?? "";
            _noteTitle.IsEnabled = n is not null;
            _noteText.IsEnabled = n is not null;
        }
        finally { _loadingNote = false; }
    }

    private void NoteField_Changed(object sender, TextChangedEventArgs e)
    {
        if (_loadingNote) return;
        _noteSaveTimer.Stop();
        _noteSaveTimer.Start();
    }

    private void FlushNote()
    {
        _noteSaveTimer.Stop();
        if (_loadingNote) return;
        var n = SelectedNote;
        if (n is null || _noteTitle is null || _noteText is null) return;
        var newTitle = _noteTitle.Text;
        var newText = _noteText.Text;
        if (n.Title == newTitle && n.Text == newText) return;
        n.Title = newTitle;
        n.Text = newText;
        _c.Notes.Touch(n, notify: false);
        RebuildNotesList();
    }

    private void OnNotesChanged(object? sender, EventArgs e) { /* список перестраивается при открытии вкладки */ }

    // =====================================================================
    //  Быстрые действия
    // =====================================================================

    private UIElement BuildQuickPanel()
    {
        var root = new Grid { Margin = new Thickness(10, 8, 10, 10) };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var grid = new UniformGrid { Columns = 3, Rows = 2 };
        Button Tile(string glyph, string title, string sub, Func<Task> action, out TextBlock subText, out TextBlock glyphText)
        {
            var btn = SoftButton("", "", action);
            btn.Margin = new Thickness(3);
            btn.Padding = new Thickness(9, 8, 8, 8);
            btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            btn.VerticalContentAlignment = VerticalAlignment.Center;
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(31) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var circle = new Border { Width = 27, Height = 27, CornerRadius = new CornerRadius(9), VerticalAlignment = VerticalAlignment.Center };
            circle.SetResourceReference(Border.BackgroundProperty, "IslandAccentSoft");
            glyphText = GlyphText(glyph, 13, "IslandAccent");
            circle.Child = glyphText;
            row.Children.Add(circle);
            var sp = new StackPanel { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Text(title, 11.5, "IslandFg", FontWeights.SemiBold, trim: true));
            subText = Text(sub, 9.3, "IslandMuted", trim: true, margin: new Thickness(0, 2, 0, 0));
            sp.Children.Add(subText);
            Grid.SetColumn(sp, 1);
            row.Children.Add(sp);
            btn.Content = row;
            return btn;
        }

        grid.Children.Add(Tile("\uE722", "Снимок", "Выделить область", async () => await _c.TakeScreenshotAsync(), out _, out _));
        grid.Children.Add(Tile("\uE768", "Фокус", "Запустить", () =>
        {
            if (_c.Focus.Running) _c.Focus.TogglePause(); else _c.StartFocus();
            RefreshLive();
            return Task.CompletedTask;
        }, out _quickFocusSub, out _quickFocusGlyph));
        grid.Children.Add(Tile("\uE708", "Тихий режим", "Выключен", () =>
        {
            _c.ToggleQuietMode();
            RefreshLive();
            return Task.CompletedTask;
        }, out _quickQuietSub, out _));
        grid.Children.Add(Tile("\uE8C8", "Буфер", "Запомнить текущее", () =>
        {
            bool ok = _c.CaptureClipboardNow();
            if (ok && _clipFooter is not null) _clipFooter.Text = "Добавлено в историю";
            return Task.CompletedTask;
        }, out _, out _));
        grid.Children.Add(Tile("\uE70F", "Заметка", "Создать новую", () =>
        {
            FlushNote();
            var n = _c.Notes.Create("Новая заметка", "");
            _selectedNoteId = n.Id;
            _c.Toast("Заметка создана", "\uE70F");
            if (_c.Settings.Current.ModuleNotes) SelectTab("notes", rebuild: true);
            return Task.CompletedTask;
        }, out _, out _));
        grid.Children.Add(Tile("\uE8D6", "Демо-медиа", "Проверка плеера", () =>
        {
            _c.Settings.Set(s => s.MediaDemoMode = !s.MediaDemoMode, nameof(AppSettings.MediaDemoMode));
            RefreshLive();
            return Task.CompletedTask;
        }, out _quickDemoSub, out _));
        root.Children.Add(grid);

        var foot = new Grid { Margin = new Thickness(3, 6, 3, 0) };
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _quickStopFocus = SoftButton("Остановить фокус", "Завершить сессию фокуса", () =>
        {
            _c.StopFocus();
            RefreshLive();
            return Task.CompletedTask;
        });
        _quickStopFocus.Padding = new Thickness(9, 5, 9, 5);
        _quickStopFocus.FontSize = 10.5;
        _quickStopFocus.SetResourceReference(Control.ForegroundProperty, "IslandDanger");
        _quickStopFocus.Visibility = Visibility.Collapsed;
        foot.Children.Add(_quickStopFocus);
        var openCenter = SoftButton("Открыть центр  →", "Центр управления", () => { _c.ShowCenter(); return Task.CompletedTask; });
        openCenter.Padding = new Thickness(9, 5, 9, 5);
        openCenter.FontSize = 10.5;
        Grid.SetColumn(openCenter, 1);
        foot.Children.Add(openCenter);
        Grid.SetRow(foot, 1);
        root.Children.Add(foot);
        return root;
    }

    private void UpdateQuickPanel()
    {
        if (_quickFocusSub is null) return;
        var f = _c.Focus;
        var s = _c.Settings.Current;
        _quickFocusSub.Text = f.Running
            ? (f.Paused ? "Продолжить · " : "Пауза · ") + FocusService.Format(f.RemainingSeconds)
            : $"Запустить · {s.FocusMinutes} мин";
        _quickFocusGlyph!.Text = f.Running && !f.Paused ? "\uE769" : "\uE768";
        _quickQuietSub!.Text = _c.QuietMode ? "Включён · не беспокоить" : "Выключен";
        _quickDemoSub!.Text = _c.Media.DemoMode ? "Включён · нажмите, чтобы выйти" : "Проверка плеера";
        if (_quickStopFocus is not null) _quickStopFocus.Visibility = f.Running ? Visibility.Visible : Visibility.Collapsed;
        // Подпись «Тихий режим» меняем через родительский StackPanel.
        if (_quickQuietSub.Parent is StackPanel sp && sp.Children.Count > 0 && sp.Children[0] is TextBlock title)
            title.Text = _c.QuietMode ? "Тихий режим вкл." : "Тихий режим";
    }

    // =====================================================================
    //  Буфер обмена
    // =====================================================================

    private UIElement BuildClipboardPanel()
    {
        var root = new Grid { Margin = new Thickness(12, 9, 12, 10) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var head = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var caption = Text("ИСТОРИЯ БУФЕРА", 8.5, "IslandSubtle", FontWeights.SemiBold);
        caption.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(caption);
        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        var cap = SoftButton("Запомнить текущее", "Добавить содержимое буфера в историю", () =>
        {
            bool ok = _c.CaptureClipboardNow();
            if (_clipFooter is not null) _clipFooter.Text = ok ? "Добавлено в историю" : "В буфере нет текста или изображения";
            return Task.CompletedTask;
        });
        cap.Padding = new Thickness(9, 5, 9, 5); cap.FontSize = 10.2; cap.Margin = new Thickness(0, 0, 5, 0);
        var clear = SoftButton("Очистить", "Удалить всю историю", () =>
        {
            _c.Clipboard.Clear();
            if (_clipFooter is not null) _clipFooter.Text = "История очищена";
            return Task.CompletedTask;
        });
        clear.Padding = new Thickness(9, 5, 9, 5); clear.FontSize = 10.2;
        clear.SetResourceReference(Control.ForegroundProperty, "IslandDanger");
        btns.Children.Add(cap); btns.Children.Add(clear);
        Grid.SetColumn(btns, 1);
        head.Children.Add(btns);
        root.Children.Add(head);

        var scroll = new ScrollViewer { Style = (Style)FindResource("IslandScroll") };
        _clipStack = new StackPanel();
        scroll.Content = _clipStack;
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        _clipFooter = Text("Клик по записи — скопировать её в буфер", 9.5, "IslandSubtle", margin: new Thickness(2, 5, 0, 0));
        Grid.SetRow(_clipFooter, 2);
        root.Children.Add(_clipFooter);

        RebuildClipboardList();
        return root;
    }

    private void RebuildClipboardList()
    {
        if (_clipStack is null) return;
        _clipStack.Children.Clear();
        var entries = _c.Clipboard.Entries;
        if (entries.Count == 0)
        {
            var empty = Text("История пуста.\nСкопируйте текст или изображение в любом приложении — запись появится здесь.", 10.5, "IslandSubtle");
            empty.Margin = new Thickness(4, 12, 4, 0);
            empty.TextAlignment = TextAlignment.Center;
            _clipStack.Children.Add(empty);
            return;
        }
        foreach (var entry in entries)
        {
            var captured = entry;
            var btn = SoftButton("", "", () =>
            {
                bool ok = _c.Clipboard.CopyEntry(captured);
                if (_clipFooter is not null) _clipFooter.Text = ok ? "Скопировано в буфер обмена" : "Не удалось скопировать запись";
                return Task.CompletedTask;
            });
            btn.HorizontalAlignment = HorizontalAlignment.Stretch;
            btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            btn.Padding = new Thickness(9, 6, 9, 6);
            btn.Margin = new Thickness(0, 0, 0, 4);
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var glyph = GlyphText(entry.Kind == "Image" ? "\uEB9F" : "\uE8C8", 12, "IslandAccent");
            glyph.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(glyph);
            var sp = new StackPanel();
            var text = entry.Kind == "Image" ? "Изображение" : entry.Text.Replace("\r", "").Replace("\n", " ");
            sp.Children.Add(Text(Shorten(text, 62), 11, "IslandFg", trim: true));
            sp.Children.Add(Text(entry.CreatedAt.ToString("dd.MM · HH:mm"), 9, "IslandSubtle", margin: new Thickness(0, 2, 0, 0)));
            Grid.SetColumn(sp, 1);
            row.Children.Add(sp);
            var tag = Text(entry.Kind == "Image" ? "PNG" : "ТЕКСТ", 8, "IslandMuted", FontWeights.SemiBold, horizontal: HorizontalAlignment.Right);
            tag.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(tag, 2);
            row.Children.Add(tag);
            btn.Content = row;
            _clipStack.Children.Add(btn);
        }
    }

    private void OnClipboardChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => OnClipboardChanged(sender, e))); return; }
        if (_expanded && _currentTab == "clipboard") RebuildClipboardList();
    }

    // =====================================================================
    //  Команды
    // =====================================================================

    private UIElement BuildCommandsPanel()
    {
        var root = new Grid { Margin = new Thickness(12, 9, 12, 10) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var searchBox = new Grid();
        _commandBox = new TextBox { Style = (Style)FindResource("IslandTextBox"), FontSize = 12.5, Padding = new Thickness(30, 7, 9, 7) };
        _commandBox.TextChanged += (_, _) => RebuildCommandList(_commandBox.Text);
        _commandBox.PreviewKeyDown += CommandBox_PreviewKeyDown;
        searchBox.Children.Add(_commandBox);
        var searchGlyph = GlyphText("\uE721", 12, "IslandSubtle");
        searchGlyph.HorizontalAlignment = HorizontalAlignment.Left;
        searchGlyph.Margin = new Thickness(10, 0, 0, 0);
        searchGlyph.IsHitTestVisible = false;
        searchBox.Children.Add(searchGlyph);
        root.Children.Add(searchBox);

        var scroll = new ScrollViewer { Style = (Style)FindResource("IslandScroll"), Margin = new Thickness(0, 6, 0, 0) };
        _commandStack = new StackPanel();
        scroll.Content = _commandStack;
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        _commandDefs.AddRange(new CommandDef[]
        {
            new("Открыть центр управления", "Полное окно настроек и панелей", "\uE80F", () => { _c.ShowCenter(); return Task.CompletedTask; }),
            new("Снимок экрана", "Выделить область и сохранить PNG", "\uE722", async () => await _c.TakeScreenshotAsync()),
            new("Новая заметка", "Создать и сразу открыть для ввода", "\uE70F", () => { _c.QuickNote(); return Task.CompletedTask; }),
            new("Фокус: запустить / пауза", "Таймер концентрации", "\uE916", () => { if (_c.Focus.Running) _c.Focus.TogglePause(); else _c.StartFocus(); RefreshLive(); return Task.CompletedTask; }),
            new("Остановить фокус", "Завершить текущую сессию", "\uE71A", () => { _c.StopFocus(); RefreshLive(); return Task.CompletedTask; }),
            new("Тихий режим", "Включить или выключить «не беспокоить»", "\uE708", () => { _c.ToggleQuietMode(); RefreshLive(); return Task.CompletedTask; }),
            new("Демо-режим медиа", "Проверить плеер без запущенной музыки", "\uE8D6", () => { _c.Settings.Set(s => s.MediaDemoMode = !s.MediaDemoMode, nameof(AppSettings.MediaDemoMode)); RefreshLive(); return Task.CompletedTask; }),
            new("История буфера", "Перейти к вкладке буфера обмена", "\uE8C8", () => { SelectTab("clipboard", rebuild: true); return Task.CompletedTask; }),
            new("Заметки", "Перейти к вкладке заметок", "\uE70F", () => { SelectTab("notes", rebuild: true); return Task.CompletedTask; }),
            new("Настройки оформления", "Тема, акцент, материал, фон", "\uE790", () => { _c.ShowCenter("appearance"); return Task.CompletedTask; }),
            new("Настройки уведомлений", "Длительность, звук, системный журнал", "\uE7E7", () => { _c.ShowCenter("notifications"); return Task.CompletedTask; }),
            new("Свернуть островок", "Закрыть раскрытую панель", "\uE70D", () => { _pinned = false; SetExpanded(false, true); return Task.CompletedTask; }),
            new("Выход из приложения", "Полностью закрыть The Down Island", "\uE7E8", () => { _c.Shutdown(); return Task.CompletedTask; }),
        });
        RebuildCommandList("");
        return root;
    }

    private void RebuildCommandList(string query)
    {
        if (_commandStack is null) return;
        _commandStack.Children.Clear();
        _commandButtons.Clear();
        _commandIndex = 0;
        var q = (query ?? "").Trim();
        IEnumerable<CommandDef> filtered = _commandDefs;
        if (q.Length > 0)
            filtered = _commandDefs.Where(d => d.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || d.Sub.Contains(q, StringComparison.OrdinalIgnoreCase));
        var list = filtered.ToList();
        if (list.Count == 0)
        {
            var none = Text("Ничего не найдено. Попробуйте другой запрос.", 10.5, "IslandSubtle");
            none.Margin = new Thickness(4, 10, 4, 0);
            none.TextAlignment = TextAlignment.Center;
            _commandStack.Children.Add(none);
            return;
        }
        for (int i = 0; i < list.Count; i++)
        {
            var def = list[i];
            var btn = SoftButton("", "", async () =>
            {
                DismissNotification();
                await def.Run();
            });
            btn.HorizontalAlignment = HorizontalAlignment.Stretch;
            btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            btn.Padding = new Thickness(9, 6, 9, 6);
            btn.Margin = new Thickness(0, 0, 0, 4);
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(GlyphText(def.Glyph, 12, "IslandAccent"));
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 0) };
            sp.Children.Add(Text(def.Title, 11.5, "IslandFg", FontWeights.SemiBold, trim: true));
            sp.Children.Add(Text(def.Sub, 9.3, "IslandMuted", trim: true, margin: new Thickness(0, 2, 0, 0)));
            Grid.SetColumn(sp, 1);
            row.Children.Add(sp);
            var enter = Text("↵", 11, "IslandSubtle", horizontal: HorizontalAlignment.Right);
            enter.VerticalAlignment = VerticalAlignment.Center;
            enter.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
            Grid.SetColumn(enter, 2);
            row.Children.Add(enter);
            btn.Content = row;
            _commandButtons.Add(btn);
            _commandStack.Children.Add(btn);
        }
        UpdateCommandSelection();
    }

    private void UpdateCommandSelection()
    {
        for (int i = 0; i < _commandButtons.Count; i++)
        {
            var btn = _commandButtons[i];
            bool sel = i == _commandIndex;
            btn.SetResourceReference(Control.BorderBrushProperty, sel ? "IslandAccent" : "IslandBorder");
            btn.SetResourceReference(Control.BackgroundProperty, sel ? "IslandAccentSoft" : "IslandPanel");
            if (btn.Content is Grid g && g.Children.Count > 2 && g.Children[2] is TextBlock enter)
                enter.Visibility = sel ? Visibility.Visible : Visibility.Collapsed;
        }
        if (_commandIndex >= 0 && _commandIndex < _commandButtons.Count)
            _commandButtons[_commandIndex].BringIntoView();
    }

    private async void CommandBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down)
        {
            e.Handled = true;
            if (_commandButtons.Count == 0) return;
            _commandIndex = (_commandIndex + 1) % _commandButtons.Count;
            UpdateCommandSelection();
        }
        else if (e.Key == Key.Up)
        {
            e.Handled = true;
            if (_commandButtons.Count == 0) return;
            _commandIndex = (_commandIndex - 1 + _commandButtons.Count) % _commandButtons.Count;
            UpdateCommandSelection();
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (_commandIndex < 0 || _commandIndex >= _commandButtons.Count) return;
            if (_commandButtons[_commandIndex].Tag is CommandDef def)
            {
                DismissNotification();
                await def.Run();
                return;
            }
            // Tag не задан у кнопок — запускаем через RaiseEvent нажатия.
            _commandButtons[_commandIndex].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _pinned = false;
            SetExpanded(false, true);
        }
    }

    // =====================================================================
    //  Уведомления
    // =====================================================================

    public void EnqueueNotification(IslandNotification n)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => EnqueueNotification(n))); return; }
        if (_c.QuietMode && !n.BypassQuiet && !n.Critical) return;
        if (!n.BypassQuiet && _c.Settings.Current.HideNotificationText && !string.IsNullOrEmpty(n.Body))
            n.Body = "Содержимое скрыто в настройках";
        var key = n.Source + "|" + n.Title + "|" + n.Body;
        if (n.Id == _lastNotifKey) return;
        if (key == _lastNotifKey && (DateTime.Now - _lastNotifAt).TotalSeconds < 1.5) return;
        _lastNotifKey = key;
        _lastNotifAt = DateTime.Now;
        _notifQueue.Enqueue(n);
        if (_currentNotif is null) ShowNextNotification();
    }

    private void ShowNextNotification()
    {
        if (_currentNotif is not null || _notifQueue.Count == 0) return;
        var n = _notifQueue.Dequeue();
        _currentNotif = n;
        var pal = _palette ?? ThemeManager.BuildIslandPalette(_c.Settings.Current);
        var accent = !string.IsNullOrWhiteSpace(n.AccentHex) ? ThemeManager.Hex(n.AccentHex) : pal.Accent;
        NotifGlyphBg.Background = new SolidColorBrush(ThemeManager.WithAlpha(accent, pal.IsDark ? 0.2 : 0.16));
        NotifGlyph.Text = string.IsNullOrWhiteSpace(n.Glyph) ? "\uE7E7" : n.Glyph;
        NotifGlyph.SetResourceReference(TextBlock.ForegroundProperty, "IslandAccent");
        NotifSource.Text = n.Source;
        NotifSource.SetResourceReference(TextBlock.ForegroundProperty, "IslandAccent");
        NotifTitle.Text = string.IsNullOrWhiteSpace(n.Title) ? n.Source : n.Title;
        bool hasBody = !string.IsNullOrWhiteSpace(n.Body);
        NotifBody.Text = n.Body;
        NotifBody.Visibility = hasBody ? Visibility.Visible : Visibility.Collapsed;
        NotifBody.SetResourceReference(TextBlock.ForegroundProperty, "IslandMuted");

        NotifAction1.Content = n.ActionLabel;
        NotifAction1.Visibility = n.Action != IslandNotificationAction.None && !string.IsNullOrWhiteSpace(n.ActionLabel) ? Visibility.Visible : Visibility.Collapsed;
        NotifAction2.Content = n.ActionLabel2;
        NotifAction2.Visibility = n.Action2 != IslandNotificationAction.None && !string.IsNullOrWhiteSpace(n.ActionLabel2) ? Visibility.Visible : Visibility.Collapsed;

        _notifHeight = hasBody ? 84 : (NotifAction1.Visibility == Visibility.Visible || NotifAction2.Visibility == Visibility.Visible ? 68 : 64);
        int version = ++_notifVersion;
        NotifCard.Margin = new Thickness(0, 8, 0, 0);
        NotifCard.Visibility = Visibility.Visible;
        NotifCard.Height = _notifHeight;
        NotifCard.BeginAnimation(HeightProperty, new DoubleAnimation(0, _notifHeight, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        });
        NotifCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { FillBehavior = FillBehavior.Stop });
        NotifCard.Opacity = 1;

        StartNotifTimer();
        try { if (_c.Settings.Current.NotificationSound && !_c.QuietMode) System.Media.SystemSounds.Asterisk.Play(); } catch { }
    }

    private void StartNotifTimer()
    {
        _notifTimer.Stop();
        double seconds = Math.Clamp(_c.Settings.Current.NotificationSeconds, 3, 20);
        if (_currentNotif is not null && (_currentNotif.Action != IslandNotificationAction.None || _currentNotif.Action2 != IslandNotificationAction.None)) seconds += 2;
        _notifTimer.Interval = TimeSpan.FromSeconds(seconds);
        _notifTimer.Start();
    }

    private void DismissNotification()
    {
        _notifTimer.Stop();
        if (_currentNotif is null) return;
        int version = ++_notifVersion;
        var anim = new DoubleAnimation(NotifCard.ActualHeight, 0, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }, FillBehavior = FillBehavior.Stop
        };
        anim.Completed += (_, _) =>
        {
            if (version != _notifVersion) return;
            NotifCard.Visibility = Visibility.Collapsed;
            NotifCard.Height = 0;
            NotifCard.Margin = new Thickness(0);
            NotifCard.Opacity = 0;
            _currentNotif = null;
            if (_notifQueue.Count > 0)
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(240) };
                t.Tick += (_, _) => { t.Stop(); if (_currentNotif is null) ShowNextNotification(); };
                t.Start();
            }
        };
        NotifCard.BeginAnimation(HeightProperty, null);
        NotifCard.Height = NotifCard.ActualHeight;
        NotifCard.BeginAnimation(HeightProperty, anim);
        NotifCard.BeginAnimation(OpacityProperty, new DoubleAnimation(NotifCard.Opacity, 0, TimeSpan.FromMilliseconds(160)) { FillBehavior = FillBehavior.Stop });
    }

    private void NotifAction1_Click(object sender, RoutedEventArgs e)
    {
        var n = _currentNotif;
        if (n is null) return;
        DismissNotification();
        _c.ExecuteNotificationAction(n, n.Action, n.ActionArg);
    }

    private void NotifAction2_Click(object sender, RoutedEventArgs e)
    {
        var n = _currentNotif;
        if (n is null) return;
        DismissNotification();
        _c.ExecuteNotificationAction(n, n.Action2, n.ActionArg2);
    }

    private void NotifClose_Click(object sender, RoutedEventArgs e) => DismissNotification();

    // =====================================================================
    //  Часы, компактный вид, полноэкранный режим
    // =====================================================================

    private void OnClockTick()
    {
        _clockTicks++;
        _lastSnap = _c.SystemInfo.Sample();
        RefreshLive();
        UpdateVisibilityRules();
    }

    private void UpdateVisibilityRules()
    {
        var s = _c.Settings.Current;
        bool fs = s.HideInFullscreen && _c.SystemInfo.IsFullscreenActive();
        if (fs && !_fullscreenHidden)
        {
            _fullscreenHidden = true;
            BeginAnimation(OpacityProperty, null);
            Opacity = 0;
            IsHitTestVisible = false;
        }
        else if (!fs && _fullscreenHidden)
        {
            _fullscreenHidden = false;
            IsHitTestVisible = true;
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
        }
        if (_fullscreenHidden) return;

        if (s.HideWhenIdle)
        {
            double idle = Native.GetIdleSeconds();
            if (idle > 25 && !_expanded && !_hoverIsland && !_idleDimmed)
            {
                _idleDimmed = true;
                BeginAnimation(OpacityProperty, null);
                Opacity = 0.35;
            }
            else if ((idle < 2 || _hoverIsland || _expanded) && _idleDimmed)
            {
                _idleDimmed = false;
                BeginAnimation(OpacityProperty, null);
                Opacity = 1;
            }
        }
        else if (_idleDimmed)
        {
            _idleDimmed = false;
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
        }
    }

    private void RefreshLive()
    {
        if (_c is null) return;
        var now = DateTime.Now;
        var media = _c.Media;
        bool has = media.HasSession && !string.IsNullOrWhiteSpace(media.Title);
        CompactTime.Text = now.ToString("HH:mm");
        if (_c.Focus.Running)
            CompactStatus.Text = $"Фокус · {FocusService.Format(_c.Focus.RemainingSeconds)}" + (_c.Focus.Paused ? " (пауза)" : "");
        else if (has && media.IsPlaying)
            CompactStatus.Text = string.IsNullOrWhiteSpace(media.Artist) ? media.Title : $"{media.Title} — {media.Artist}";
        else
            CompactStatus.Text = now.ToString("dd MMM, ddd", _ru);

        CompactFocus.Visibility = _c.Focus.Running ? Visibility.Visible : Visibility.Collapsed;
        CompactMediaGlyph.SetResourceReference(TextBlock.ForegroundProperty, has && media.IsPlaying ? "IslandAccent" : "IslandMuted");
        CompactNetGlyph.SetResourceReference(TextBlock.ForegroundProperty, "IslandMuted");

        var snap = _lastSnap;
        if (snap is not null)
        {
            if (snap.BatteryPresent && snap.BatteryPercent is int bp)
            {
                CompactBatteryGlyph.Visibility = Visibility.Visible;
                CompactBatteryGlyph.Text = snap.BatteryCharging ? "\uE83E" : "\uE83F";
                CompactBatteryText.Text = bp + "%";
            }
            else
            {
                CompactBatteryGlyph.Visibility = Visibility.Collapsed;
                CompactBatteryText.Text = "";
            }
            CompactNetGlyph.Text = snap.NetworkConnected ? "\uE701" : "\uE774";
        }
        CompactBatteryText.SetResourceReference(TextBlock.ForegroundProperty, "IslandFg");
        CompactStatus.SetResourceReference(TextBlock.ForegroundProperty, "IslandMuted");

        if (!_expanded) return;
        if (_currentTab == "media") UpdateMediaPanel();
        else if (_currentTab == "dashboard") UpdateDashboard();
        else if (_currentTab == "quick") UpdateQuickPanel();
    }

    private void OnMediaOrAudioChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => OnMediaOrAudioChanged(sender, e))); return; }
        if (_expanded && _currentTab == "media") UpdateMediaPanel();
        if (!_expanded || _currentTab != "dashboard") RefreshCompactOnly();
    }

    private void RefreshCompactOnly()
    {
        var media = _c.Media;
        bool has = media.HasSession && !string.IsNullOrWhiteSpace(media.Title);
        if (_c.Focus.Running)
            CompactStatus.Text = $"Фокус · {FocusService.Format(_c.Focus.RemainingSeconds)}" + (_c.Focus.Paused ? " (пауза)" : "");
        else if (has && media.IsPlaying)
            CompactStatus.Text = string.IsNullOrWhiteSpace(media.Artist) ? media.Title : $"{media.Title} — {media.Artist}";
        CompactMediaGlyph.SetResourceReference(TextBlock.ForegroundProperty, has && media.IsPlaying ? "IslandAccent" : "IslandMuted");
    }

    // =====================================================================
    //  Вспомогательные фабрики элементов
    // =====================================================================

    private static TextBlock Text(string text, double size, string fgKey, FontWeight? weight = null, bool trim = false,
        bool display = false, Thickness margin = default, bool wrap = false, HorizontalAlignment horizontal = HorizontalAlignment.Stretch)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontFamily = (FontFamily)Application.Current.FindResource(display ? "DisplayFont" : "UiFont"),
            TextTrimming = trim ? TextTrimming.CharacterEllipsis : TextTrimming.None,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            Margin = margin,
            HorizontalAlignment = horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (weight is not null) tb.FontWeight = weight.Value;
        tb.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
        return tb;
    }

    private static TextBlock GlyphText(string glyph, double size, string fgKey)
    {
        var tb = new TextBlock
        {
            Text = glyph,
            FontSize = size,
            FontFamily = (FontFamily)Application.Current.FindResource("GlyphFont"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        TextOptions.SetTextFormattingMode(tb, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(tb, TextRenderingMode.Grayscale);
        tb.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
        return tb;
    }

    private Button IconButton(string glyph, string tip, RoutedEventHandler click)
    {
        var b = new Button { Style = (Style)FindResource("IslandIconBtn"), Content = glyph, ToolTip = tip };
        b.Click += click;
        return b;
    }

    private Button SoftButton(string text, string tip, Func<Task> click)
    {
        var b = new Button { Style = (Style)FindResource("IslandSoftBtn"), Content = text, ToolTip = string.IsNullOrEmpty(tip) ? null : tip };
        b.Click += async (_, _) =>
        {
            try { await click(); }
            catch (Exception ex) { AppPaths.Log("Островок: " + ex.Message); }
        };
        return b;
    }

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..Math.Max(0, max - 1)] + "…";
}
