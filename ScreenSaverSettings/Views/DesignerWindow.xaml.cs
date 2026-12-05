using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using ScreenSaverSettings.Screensaver;
using ScreenSaverSettings.Services;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;

namespace ScreenSaverSettings.Views;

/// <summary>
/// A "what you see is what you get" designer for the Custom style: the real screen saver background,
/// with text, the time, pictures and shapes you place by dragging.
/// </summary>
public partial class DesignerWindow : FluentWindow
{
    private const double H = 1080;
    private const double SnapDistance = 14;

    private static readonly string[] SwatchColors =
    {
        "#FFFFFF", "#000000", "#767676", "#FFB900", "#FF8C00", "#E81123",
        "#E3008C", "#B146C2", "#0078D4", "#00B7C3", "#00CC6A", "#10893E",
    };

    private static readonly string[] PreferredFonts =
    {
        "Segoe UI Variable Display", "Segoe UI", "Bahnschrift", "Arial", "Verdana", "Tahoma", "Trebuchet MS",
        "Georgia", "Times New Roman", "Cambria", "Consolas", "Cascadia Code", "Comic Sans MS", "Impact",
        "Segoe Print", "Segoe Script", "Ink Free", "Gabriola", "Segoe UI Black",
    };

    private readonly ModernSaverOptions _baseOptions;
    private readonly List<MonitorInfo> _monitors;
    private readonly List<DesignScreen> _screens;
    private DesignScreen _screen;
    private double _w;
    private readonly Dictionary<DesignItem, FrameworkElement> _elements = new(ReferenceEqualityComparer.Instance);
    private readonly Stack<string> _undo = new();
    private readonly Stack<string> _redo = new();
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    private SaverDesign _design;
    private DesignItem? _selected;
    private bool _loading;
    private string? _lastChangeKey;
    private DateTime _lastChangeAt;

    private DragMode _drag;
    private Point _dragStart;
    private string? _dragSnapshot;
    private bool _dragMoved;
    private (double X, double Y, double Width, double Height, double FontSize) _startBox;

    private enum DragMode
    {
        None,
        Move,
        Resize,
    }

    /// <summary>A screen you can design for. <paramref name="Key"/> is how items refer to it ("Main" or "Left screen").</summary>
    private sealed record DesignScreen(string Key, string Name, double Aspect);

    public DesignerWindow(ModernSaverOptions options)
    {
        InitializeComponent();
        WindowSizing.FitToWorkArea(this);

        _baseOptions = options.Clone();
        _design = options.Design.Clone();

        // The screens you can design: every connected one, plus any the design still uses that isn't connected now.
        _monitors = Monitors.GetAll();
        _screens = _monitors
            .Select(m => new DesignScreen(Monitors.KeyFor(m), m.Label,
                (double)(m.Bounds.Right - m.Bounds.Left) / Math.Max(1, m.Bounds.Bottom - m.Bounds.Top)))
            .ToList();
        if (_screens.Count == 0)
        {
            _screens.Add(new DesignScreen(ModernSaverOptions.MainScreen, "Main screen",
                SystemParameters.PrimaryScreenWidth / Math.Max(1, SystemParameters.PrimaryScreenHeight)));
        }

        AssignScreens();
        foreach (var key in _design.Items.Select(i => i.Screen).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!string.Equals(key, ModernSaverOptions.AllScreens, StringComparison.OrdinalIgnoreCase)
                && !_screens.Any(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase)))
            {
                _screens.Add(new DesignScreen(key, $"{key} (not connected)", 16.0 / 9));
            }
        }

        _screen = _screens[0];
        BuildScreenButtons();
        SetStageShape();

        foreach (var shape in new System.Windows.Shapes.Shape[] { VerticalGuide, HorizontalGuide, SelectionBox })
        {
            shape.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "AccentFillColorDefaultBrush");
        }

        ResizeHandle.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");

        BuildThemeSwatches();
        BuildColorSwatches(SolidSwatches, "Solid", hex => ChangeDesign("solid", () => _design.SolidColor = hex, background: true));
        BuildColorSwatches(ItemSwatches, "Item", hex => ChangeItem("color", item => item.Color = hex));
        FontCombo.ItemsSource = AvailableFonts();

        // The stage takes keyboard focus when clicked, so Delete and the arrow keys act on the design.
        Stage.Focusable = true;
        Stage.FocusVisualStyle = null;
        ItemsLayer.MouseLeftButtonDown += ItemsLayer_MouseLeftButtonDown;
        ResizeHandle.MouseLeftButtonDown += ResizeHandle_MouseLeftButtonDown;
        Stage.MouseMove += Stage_MouseMove;
        Stage.MouseLeftButtonUp += (_, _) => EndDrag();
        Stage.LostMouseCapture += (_, _) => EndDrag();
        PreviewKeyDown += OnPreviewKeyDown;

        _clockTimer.Tick += (_, _) => RefreshClocks();

        Loaded += (_, _) =>
        {
            SystemThemeWatcher.Watch(this, WindowBackdropType.Mica, updateAccents: true);
            RenderBackground();
            RenderItems();
            Select(null);
            _clockTimer.Start();
        };
        Closed += (_, _) =>
        {
            _clockTimer.Stop();
            BackgroundLayer.Content = null;
            try
            {
                // Pictures tried and then removed (or not saved) aren't needed.
                SaverDesign.DeleteUnusedPictures(Saved ? _design : ModernSaverOptions.Load().Design);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
            }
        };
    }

    /// <summary>True once the design was saved.</summary>
    public bool Saved { get; private set; }

    public SaverDesign Design => _design;

    // ----- Screens -----

    /// <summary>
    /// Designs made before screens could be picked: everything shows on all screens, except the clock and date,
    /// which go where "Show the time on" put them.
    /// </summary>
    private void AssignScreens()
    {
        var timeKey = string.Equals(_baseOptions.TimeScreens, ModernSaverOptions.AllScreens, StringComparison.OrdinalIgnoreCase)
            ? ModernSaverOptions.AllScreens
            : Monitors.KeyFor(_monitors.FirstOrDefault(m =>
                string.Equals(m.DeviceName, _baseOptions.TimeScreens, StringComparison.OrdinalIgnoreCase)));
        foreach (var item in _design.Items.Where(i => i.Screen is null))
        {
            item.Screen = item.ShowsTime ? timeKey : ModernSaverOptions.AllScreens;
        }
    }

    private void BuildScreenButtons()
    {
        ScreenPicker.Visibility = _screens.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var screen in _screens)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new SymbolIcon { Symbol = SymbolRegular.Desktop24, FontSize = 16, Margin = new Thickness(0, 0, 8, 0) });
            content.Children.Add(new TextBlock { Text = screen.Name, VerticalAlignment = VerticalAlignment.Center });
            var button = new RadioButton
            {
                GroupName = "Screen",
                Style = (Style)FindResource(typeof(System.Windows.Controls.Primitives.ToggleButton)),
                Content = content,
                Tag = screen,
                Height = 34,
                Padding = new Thickness(12, 0, 14, 0),
                Margin = new Thickness(0, 0, 6, 0),
                IsChecked = ReferenceEquals(screen, _screen),
            };
            AutomationPropertiesHelper(button, "Design the " + screen.Name);
            button.Checked += (_, _) => ShowScreen(screen);
            ScreenButtons.Children.Add(button);
        }
    }

    /// <summary>Switches the stage to another screen: its shape, and the things that show on it.</summary>
    private void ShowScreen(DesignScreen screen)
    {
        if (ReferenceEquals(screen, _screen))
        {
            return;
        }

        EndDrag();
        _screen = screen;
        foreach (var button in ScreenButtons.Children.OfType<RadioButton>())
        {
            button.IsChecked = ReferenceEquals(button.Tag, screen);
        }

        SetStageShape();
        RenderBackground();
        RenderItems();
        Select(_selected is not null && _selected.ShowsOn(screen.Key) ? _selected : null);
    }

    private void SetStageShape()
    {
        _w = Math.Round(H * Math.Clamp(_screen.Aspect, 0.3, 3.6));
        Stage.Width = _w;
        Stage.Height = H;
        VerticalGuide.X1 = VerticalGuide.X2 = _w / 2;
        VerticalGuide.Y2 = H;
        HorizontalGuide.Y1 = HorizontalGuide.Y2 = H / 2;
        HorizontalGuide.X2 = _w;
    }

    private void ScreenCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _selected is not { } item || ScreenCombo.SelectedItem is not ComboBoxItem { Tag: string key })
        {
            return;
        }

        ChangeItem("screen", i => i.Screen = key);

        // It's no longer on the screen being designed: follow it to where it went.
        if (!item.ShowsOn(_screen.Key)
            && _screens.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase)) is { } target)
        {
            ShowScreen(target);
            Select(item);
            FooterText.Text = $"Moved to the {char.ToLower(target.Name[0])}{target.Name[1..]}. You're now designing that screen.";
        }
    }

    private void ShowScreenChoices(DesignItem item)
    {
        ScreenRow.Visibility = _screens.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        ScreenCombo.Items.Clear();
        ScreenCombo.Items.Add(new ComboBoxItem { Content = "All screens", Tag = ModernSaverOptions.AllScreens });
        foreach (var screen in _screens)
        {
            ScreenCombo.Items.Add(new ComboBoxItem { Content = screen.Name + " only", Tag = screen.Key });
        }

        ScreenCombo.SelectedItem = ScreenCombo.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(c => string.Equals((string)c.Tag, item.Screen, StringComparison.OrdinalIgnoreCase))
            ?? ScreenCombo.Items[0];
    }

    // ----- Drawing -----

    /// <summary>The real screen saver background (the same code that runs full screen), without the items.</summary>
    private void RenderBackground()
    {
        var options = _baseOptions.Clone();
        options.Style = SaverStyle.Custom;
        options.Design = _design.Clone();
        options.Design.Items.Clear();
        BackgroundLayer.Content = new SaverScene(options, new Size(1600, 900), isPreview: true, screenKey: _screen.Key);
    }

    private void RenderItems()
    {
        ItemsLayer.Children.Clear();
        _elements.Clear();
        foreach (var item in _design.Items.Where(i => i.ShowsOn(_screen.Key)))
        {
            var element = CreateEditable(item);
            ItemsLayer.Children.Add(element);
            _elements[item] = element;
        }

        UpdateSelectionVisual();
    }

    private FrameworkElement CreateEditable(DesignItem item)
    {
        var element = DesignRenderer.Create(item, DateTime.Now);
        DesignRenderer.Place(element, item, _w, H);
        element.Tag = item;
        element.Cursor = Cursors.SizeAll;
        if (element is TextBlock text)
        {
            text.Background = Brushes.Transparent; // the whole box can be grabbed, not just the letters
        }

        return element;
    }

    /// <summary>Redraws one item after a change, keeping its place in the stacking order.</summary>
    private void RefreshItem(DesignItem item)
    {
        if (!_elements.TryGetValue(item, out var old))
        {
            return;
        }

        var index = ItemsLayer.Children.IndexOf(old);
        var element = CreateEditable(item);
        ItemsLayer.Children.RemoveAt(index);
        ItemsLayer.Children.Insert(index, element);
        _elements[item] = element;
        UpdateSelectionVisual();
    }

    private void RefreshClocks()
    {
        var now = DateTime.Now;
        foreach (var (item, element) in _elements)
        {
            if (item.ShowsTime && element is TextBlock text)
            {
                text.Text = DesignRenderer.TextFor(item, now);
            }
        }

        if (_selected?.ShowsTime == true && _drag == DragMode.None)
        {
            UpdateSelectionVisual();
        }
    }

    private void UpdateSelectionVisual()
    {
        if (_selected is null || !_elements.TryGetValue(_selected, out var element))
        {
            SelectionBox.Visibility = Visibility.Collapsed;
            ResizeHandle.Visibility = Visibility.Collapsed;
            return;
        }

        ItemsLayer.UpdateLayout();
        const double pad = 8;
        var left = Canvas.GetLeft(element) - pad;
        var top = Canvas.GetTop(element) - pad;
        var width = element.ActualWidth + pad * 2;
        var height = element.ActualHeight + pad * 2;

        Canvas.SetLeft(SelectionBox, left);
        Canvas.SetTop(SelectionBox, top);
        SelectionBox.Width = Math.Max(1, width);
        SelectionBox.Height = Math.Max(1, height);
        Canvas.SetLeft(ResizeHandle, left + width - ResizeHandle.Width / 2);
        Canvas.SetTop(ResizeHandle, top + height - ResizeHandle.Height / 2);
        SelectionBox.Visibility = Visibility.Visible;
        ResizeHandle.Visibility = Visibility.Visible;
    }

    // ----- Selecting and dragging -----

    private void Select(DesignItem? item)
    {
        _selected = item;
        _lastChangeKey = null;
        ShowProperties();
        UpdateSelectionVisual();
        UpdateToolbar();
    }

    private void ItemsLayer_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var item = FindItem(e.OriginalSource as DependencyObject);
        Keyboard.Focus(Stage);
        Select(item);
        if (item is null)
        {
            return;
        }

        if (e.ClickCount == 2 && item.Kind == DesignItemKind.Text)
        {
            ItemTextBox.Focus();
            ItemTextBox.SelectAll();
            e.Handled = true;
            return;
        }

        BeginDrag(DragMode.Move, e.GetPosition(Stage));
        e.Handled = true;
    }

    private void ResizeHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_selected is not null)
        {
            BeginDrag(DragMode.Resize, e.GetPosition(Stage));
            e.Handled = true;
        }
    }

    private DesignItem? FindItem(DependencyObject? source)
    {
        while (source is not null && !ReferenceEquals(source, ItemsLayer))
        {
            if (source is FrameworkElement { Tag: DesignItem item })
            {
                return item;
            }

            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return null;
    }

    private void BeginDrag(DragMode mode, Point start)
    {
        if (_selected is null || !_elements.TryGetValue(_selected, out var element))
        {
            return;
        }

        _drag = mode;
        _dragStart = start;
        _dragMoved = false;
        _dragSnapshot = _design.ToJson();
        _startBox = (_selected.X, _selected.Y, _selected.Width,
            _selected.IsText ? element.ActualHeight / H : _selected.Height, _selected.FontSize);
        Stage.CaptureMouse();
    }

    private void Stage_MouseMove(object sender, MouseEventArgs e)
    {
        if (_drag == DragMode.None || _selected is not { } item || !_elements.TryGetValue(item, out var element))
        {
            return;
        }

        var p = e.GetPosition(Stage);
        var dx = p.X - _dragStart.X;
        var dy = p.Y - _dragStart.Y;
        if (!_dragMoved && Math.Abs(dx) < 2 && Math.Abs(dy) < 2)
        {
            return;
        }

        _dragMoved = true;

        if (_drag == DragMode.Move)
        {
            var x = _startBox.X + dx / _w;
            var y = _startBox.Y + dy / H;
            var heightFraction = item.IsText ? element.ActualHeight / H : item.Height;

            // Snap to the middle of the screen (hold Alt to place freely).
            var snapV = false;
            var snapH = false;
            if ((Keyboard.Modifiers & ModifierKeys.Alt) == 0)
            {
                if (Math.Abs((x + item.Width / 2) * _w - _w / 2) < SnapDistance)
                {
                    x = 0.5 - item.Width / 2;
                    snapV = true;
                }

                if (Math.Abs((y + heightFraction / 2) * H - H / 2) < SnapDistance)
                {
                    y = 0.5 - heightFraction / 2;
                    snapH = true;
                }
            }

            // Keep a little of it on screen so it can always be grabbed again.
            item.X = Math.Clamp(x, 0.03 - item.Width, 0.97);
            item.Y = Math.Clamp(y, 0.03 - heightFraction, 0.97);
            VerticalGuide.Visibility = snapV ? Visibility.Visible : Visibility.Collapsed;
            HorizontalGuide.Visibility = snapH ? Visibility.Visible : Visibility.Collapsed;
            DesignRenderer.Place(element, item, _w, H);
        }
        else
        {
            var width = Math.Max(0.03, _startBox.Width + dx / _w);
            if (item.IsText)
            {
                // Text grows and shrinks with its box, like resizing a text box on a slide.
                item.Width = width;
                item.FontSize = Math.Clamp(_startBox.FontSize * width / _startBox.Width, 8, 600);
                ((TextBlock)element).FontSize = item.FontSize;
            }
            else
            {
                item.Width = width;
                var keepShape = item.Kind == DesignItemKind.Picture ^ (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                item.Height = keepShape
                    ? Math.Max(0.03, _startBox.Height * width / _startBox.Width)
                    : Math.Max(0.03, _startBox.Height + dy / H);
            }

            DesignRenderer.Place(element, item, _w, H);
        }

        UpdateSelectionVisual();
    }

    private void EndDrag()
    {
        if (_drag == DragMode.None)
        {
            return;
        }

        var wasResize = _drag == DragMode.Resize;
        _drag = DragMode.None;
        VerticalGuide.Visibility = Visibility.Collapsed;
        HorizontalGuide.Visibility = Visibility.Collapsed;
        if (Stage.IsMouseCaptured)
        {
            Stage.ReleaseMouseCapture();
        }

        if (_dragMoved && _dragSnapshot is not null)
        {
            PushUndo(_dragSnapshot);
            _lastChangeKey = null;
            if (wasResize && _selected is not null)
            {
                ShowProperties(); // the size slider follows
            }
        }

        _dragSnapshot = null;
    }

    // ----- Adding and arranging -----

    private void AddItem(DesignItem item)
    {
        // Don't stack new things exactly on top of each other.
        while (_design.Items.Any(i => Math.Abs(i.X - item.X) < 0.005 && Math.Abs(i.Y - item.Y) < 0.005))
        {
            item.X += 0.025;
            item.Y += 0.03;
        }

        // New things go on the screen being designed (on every screen if there's only one).
        item.Screen ??= _screens.Count > 1 ? _screen.Key : ModernSaverOptions.AllScreens;

        PushUndo(_design.ToJson());
        _design.Items.Add(item);
        RenderItems();
        Select(item);
    }

    private void AddText_Click(object sender, RoutedEventArgs e) => AddItem(new DesignItem
    {
        Kind = DesignItemKind.Text,
        Text = "Your text",
        X = 0.3,
        Y = 0.42,
        Width = 0.4,
        FontSize = 80,
        Bold = true,
    });

    private void AddClock_Click(object sender, RoutedEventArgs e) => AddItem(new DesignItem
    {
        Kind = DesignItemKind.Clock,
        X = 0.3,
        Y = 0.36,
        Width = 0.4,
        FontSize = 160,
        Bold = true,
    });

    private void AddDate_Click(object sender, RoutedEventArgs e) => AddItem(new DesignItem
    {
        Kind = DesignItemKind.Date,
        X = 0.3,
        Y = 0.55,
        Width = 0.4,
        FontSize = 48,
    });

    private void AddShape_Click(object sender, RoutedEventArgs e) => AddItem(new DesignItem
    {
        Kind = DesignItemKind.Shape,
        X = 0.3,
        Y = 0.3,
        Width = 0.4,
        Height = 0.4,
        Color = "#000000",
        Opacity = 0.4,
        CornerRadius = 32,
        Shadow = false,
    });

    private void AddPicture_Click(object sender, RoutedEventArgs e)
    {
        if (PickPicture() is not { } path)
        {
            return;
        }

        var width = 0.35;
        var height = 0.35;
        if (DesignRenderer.LoadPicture(path) is { PixelWidth: > 0 } picture)
        {
            // Start with the picture's own shape.
            height = Math.Min(0.8, width * _w / H * picture.PixelHeight / picture.PixelWidth);
            width = height * H / _w * picture.PixelWidth / picture.PixelHeight;
        }

        AddItem(new DesignItem
        {
            Kind = DesignItemKind.Picture,
            PicturePath = path,
            X = 0.5 - width / 2,
            Y = 0.5 - height / 2,
            Width = width,
            Height = height,
            CornerRadius = 16,
        });
    }

    private void Duplicate_Click(object sender, RoutedEventArgs e) => DuplicateSelected();

    private void DuplicateSelected()
    {
        if (_selected is not null)
        {
            var copy = SaverDesign.CloneItem(_selected);
            copy.X += 0.025;
            copy.Y += 0.03;
            AddItem(copy);
        }
    }

    private void Front_Click(object sender, RoutedEventArgs e) => MoveInStack(toFront: true);

    private void Back_Click(object sender, RoutedEventArgs e) => MoveInStack(toFront: false);

    private void MoveInStack(bool toFront)
    {
        if (_selected is not { } item)
        {
            return;
        }

        PushUndo(_design.ToJson());
        _design.Items.Remove(item);
        if (toFront)
        {
            _design.Items.Add(item);
        }
        else
        {
            _design.Items.Insert(0, item);
        }

        RenderItems();
        Select(item);
    }

    private void Delete_Click(object sender, RoutedEventArgs e) => DeleteSelected();

    private void DeleteSelected()
    {
        if (_selected is not { } item)
        {
            return;
        }

        PushUndo(_design.ToJson());
        _design.Items.Remove(item);
        RenderItems();
        Select(null);
    }

    private void StartOver_Click(object sender, RoutedEventArgs e)
    {
        PushUndo(_design.ToJson());
        _design = SaverDesign.CreateStarter();
        AssignScreens();
        RenderBackground();
        RenderItems();
        Select(null);
    }

    // ----- Undo -----

    private void PushUndo(string snapshot)
    {
        if (_undo.Count == 0 || _undo.Peek() != snapshot)
        {
            _undo.Push(snapshot);
        }

        _redo.Clear();
        UpdateToolbar();
    }

    /// <summary>Saves an undo step, but only once for a run of the same change (dragging a slider, typing).</summary>
    private void PushUndoFor(string key)
    {
        var now = DateTime.UtcNow;
        if (key != _lastChangeKey || now - _lastChangeAt > TimeSpan.FromSeconds(1.5))
        {
            PushUndo(_design.ToJson());
        }

        _lastChangeKey = key;
        _lastChangeAt = now;
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();

    private void Redo_Click(object sender, RoutedEventArgs e) => Redo();

    private void Undo()
    {
        if (_undo.Count > 0)
        {
            _redo.Push(_design.ToJson());
            Restore(_undo.Pop());
        }
    }

    private void Redo()
    {
        if (_redo.Count > 0)
        {
            _undo.Push(_design.ToJson());
            Restore(_redo.Pop());
        }
    }

    private void Restore(string snapshot)
    {
        var selectedIndex = _selected is null ? -1 : _design.Items.IndexOf(_selected);
        _design = SaverDesign.FromJson(snapshot) ?? _design;
        _lastChangeKey = null;
        RenderBackground();
        RenderItems();
        var selected = selectedIndex >= 0 && selectedIndex < _design.Items.Count ? _design.Items[selectedIndex] : null;
        Select(selected is not null && selected.ShowsOn(_screen.Key) ? selected : null);
    }

    private void UpdateToolbar()
    {
        UndoButton.IsEnabled = _undo.Count > 0;
        RedoButton.IsEnabled = _redo.Count > 0;
        var hasSelection = _selected is not null;
        DuplicateButton.IsEnabled = hasSelection;
        FrontButton.IsEnabled = hasSelection;
        BackButton.IsEnabled = hasSelection;
        DeleteButton.IsEnabled = hasSelection;
    }

    // ----- Keyboard -----

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        // Typing in a box keeps its own keys (including its own undo).
        if (Keyboard.FocusedElement is TextBox or ComboBox or Slider)
        {
            return;
        }

        if (ctrl && e.Key == Key.Z)
        {
            if (shift)
            {
                Redo();
            }
            else
            {
                Undo();
            }

            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.Y)
        {
            Redo();
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.D)
        {
            DuplicateSelected();
            e.Handled = true;
        }
        else if (e.Key is Key.Delete or Key.Back && _selected is not null)
        {
            DeleteSelected();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && _selected is not null)
        {
            Select(null);
            e.Handled = true;
        }
        else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down && _selected is not null)
        {
            var step = shift ? 10 : 1;
            var dx = e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0;
            var dy = e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0;
            ChangeItem("nudge", item =>
            {
                item.X += dx / _w;
                item.Y += dy / H;
            });
            e.Handled = true;
        }
    }

    // ----- Properties panel -----

    private void ShowProperties()
    {
        _loading = true;
        var item = _selected;

        BackgroundProps.Visibility = item is null ? Visibility.Visible : Visibility.Collapsed;
        ItemProps.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;

        if (item is null)
        {
            PropertiesTitle.Text = "Background";
            PropertiesHint.Text = "Click something on the screen to change it, or add something new from the toolbar."
                + (_screens.Count > 1 ? " The background is the same on every screen." : string.Empty);
            BackgroundCombo.SelectedIndex = (int)_design.Background;
            foreach (var swatch in ThemeSwatches.Children.OfType<RadioButton>())
            {
                swatch.IsChecked = (SaverColors)swatch.Tag == _design.Colors;
            }

            CheckSwatch(SolidSwatches, _design.SolidColor);
            SolidHexBox.Text = _design.SolidColor;
            BackgroundPictureName.Text = _design.BackgroundPicture is { } picture ? Path.GetFileName(picture) : "No picture chosen yet";
            DriftToggle.IsChecked = _design.Drift;
            UpdateBackgroundRows();
        }
        else
        {
            PropertiesTitle.Text = item.Kind switch
            {
                DesignItemKind.Clock => "Clock",
                DesignItemKind.Date => "Date",
                DesignItemKind.Picture => "Picture",
                DesignItemKind.Shape => "Shape",
                _ => "Text",
            };
            PropertiesHint.Text = item.Kind switch
            {
                DesignItemKind.Clock => "Shows the current time.",
                DesignItemKind.Date => "Shows today's date.",
                DesignItemKind.Shape => "Tip: a dark, see-through shape behind text makes it easier to read.",
                DesignItemKind.Picture => "Hold Shift while resizing to change its shape.",
                _ => "Double-click text on the screen to edit it here.",
            };

            ShowScreenChoices(item);
            TextRow.Visibility = item.Kind == DesignItemKind.Text ? Visibility.Visible : Visibility.Collapsed;
            FontRows.Visibility = item.IsText ? Visibility.Visible : Visibility.Collapsed;
            ColorRow.Visibility = item.Kind == DesignItemKind.Picture ? Visibility.Collapsed : Visibility.Visible;
            PictureRow.Visibility = item.Kind == DesignItemKind.Picture ? Visibility.Visible : Visibility.Collapsed;
            CornerRow.Visibility = item.IsText ? Visibility.Collapsed : Visibility.Visible;

            ItemTextBox.Text = item.Text;
            FontCombo.SelectedItem = FontCombo.Items.OfType<string>().FirstOrDefault(f => string.Equals(f, item.Font, StringComparison.OrdinalIgnoreCase));
            FontSizeSlider.Value = Math.Clamp(item.FontSize, FontSizeSlider.Minimum, FontSizeSlider.Maximum);
            FontSizeText.Text = Math.Round(item.FontSize).ToString();
            BoldToggle.IsChecked = item.Bold;
            ItalicToggle.IsChecked = item.Italic;
            AlignLeft.IsChecked = item.Align == DesignAlign.Left;
            AlignCenter.IsChecked = item.Align == DesignAlign.Center;
            AlignRight.IsChecked = item.Align == DesignAlign.Right;
            CheckSwatch(ItemSwatches, item.Color);
            ItemHexBox.Text = item.Color;
            CornerSlider.Value = Math.Clamp(item.CornerRadius, 0, CornerSlider.Maximum);
            OpacitySlider.Value = Math.Round(Math.Clamp(item.Opacity, 0.1, 1) * 100);
            OpacityText.Text = $"{OpacitySlider.Value:0}%";
            ShadowToggle.IsChecked = item.Shadow;
        }

        _loading = false;
    }

    private void UpdateBackgroundRows()
    {
        var kind = (DesignBackground)Math.Max(0, BackgroundCombo.SelectedIndex);
        ThemeRow.Visibility = kind == DesignBackground.Colors ? Visibility.Visible : Visibility.Collapsed;
        SolidRow.Visibility = kind == DesignBackground.Solid ? Visibility.Visible : Visibility.Collapsed;
        BackgroundPictureRow.Visibility = kind == DesignBackground.Picture ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Changes the selected item, with one undo step per run of the same change.</summary>
    private void ChangeItem(string key, Action<DesignItem> change)
    {
        if (_loading || _selected is not { } item)
        {
            return;
        }

        PushUndoFor(key + ":" + _design.Items.IndexOf(item));
        change(item);
        RefreshItem(item);
    }

    private void ChangeDesign(string key, Action change, bool background)
    {
        if (_loading)
        {
            return;
        }

        PushUndoFor(key);
        change();
        if (background)
        {
            RenderBackground();
        }
    }

    private void ItemTextBox_TextChanged(object sender, TextChangedEventArgs e) =>
        ChangeItem("text", item => item.Text = ItemTextBox.Text);

    private void FontCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FontCombo.SelectedItem is string font)
        {
            ChangeItem("font", item => item.Font = font);
        }
    }

    private void FontSizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (FontSizeText is null)
        {
            return; // still being built
        }

        FontSizeText.Text = Math.Round(FontSizeSlider.Value).ToString();
        ChangeItem("size", item => item.FontSize = Math.Round(FontSizeSlider.Value));
    }

    private void Bold_Changed(object sender, RoutedEventArgs e) =>
        ChangeItem("bold", item => item.Bold = BoldToggle.IsChecked == true);

    private void Italic_Changed(object sender, RoutedEventArgs e) =>
        ChangeItem("italic", item => item.Italic = ItalicToggle.IsChecked == true);

    private void Align_Changed(object sender, RoutedEventArgs e) =>
        ChangeItem("align", item => item.Align =
            AlignLeft.IsChecked == true ? DesignAlign.Left
            : AlignRight.IsChecked == true ? DesignAlign.Right
            : DesignAlign.Center);

    private void CornerSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        ChangeItem("corners", item => item.CornerRadius = Math.Round(CornerSlider.Value));

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OpacityText is null)
        {
            return; // still being built
        }

        OpacityText.Text = $"{OpacitySlider.Value:0}%";
        ChangeItem("opacity", item => item.Opacity = Math.Round(OpacitySlider.Value) / 100);
    }

    private void Shadow_Changed(object sender, RoutedEventArgs e) =>
        ChangeItem("shadow", item => item.Shadow = ShadowToggle.IsChecked == true);

    private void ChangePicture_Click(object sender, RoutedEventArgs e)
    {
        if (PickPicture() is { } path)
        {
            ChangeItem("picture", item => item.PicturePath = path);
        }
    }

    private void ItemHexBox_Commit(object sender, RoutedEventArgs e)
    {
        if (DesignRenderer.TryParseColor(ItemHexBox.Text, out _) && _selected is not null
            && !string.Equals(ItemHexBox.Text.Trim(), _selected.Color, StringComparison.OrdinalIgnoreCase))
        {
            var hex = NormalizeHex(ItemHexBox.Text);
            ChangeItem("color", item => item.Color = hex);
            CheckSwatch(ItemSwatches, hex);
        }
    }

    private void HexBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Keyboard.ClearFocus(); // commits the color
            Stage.Focus();
            e.Handled = true;
        }
    }

    // Background

    private void BackgroundCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateBackgroundRows();
        if (_loading)
        {
            return;
        }

        var kind = (DesignBackground)Math.Max(0, BackgroundCombo.SelectedIndex);
        if (kind == DesignBackground.Picture && _design.BackgroundPicture is null)
        {
            // Nothing to show yet: ask for the picture straight away.
            if (PickPicture() is not { } path)
            {
                _loading = true;
                BackgroundCombo.SelectedIndex = (int)_design.Background;
                _loading = false;
                UpdateBackgroundRows();
                return;
            }

            ChangeDesign("background", () => _design.BackgroundPicture = path, background: false);
            BackgroundPictureName.Text = Path.GetFileName(path);
        }

        ChangeDesign("background", () => _design.Background = kind, background: true);
    }

    private void BackgroundPicture_Click(object sender, RoutedEventArgs e)
    {
        if (PickPicture() is { } path)
        {
            ChangeDesign("background-picture", () => _design.BackgroundPicture = path, background: true);
            BackgroundPictureName.Text = Path.GetFileName(path);
        }
    }

    private void SolidHexBox_Commit(object sender, RoutedEventArgs e)
    {
        if (DesignRenderer.TryParseColor(SolidHexBox.Text, out _)
            && !string.Equals(SolidHexBox.Text.Trim(), _design.SolidColor, StringComparison.OrdinalIgnoreCase))
        {
            var hex = NormalizeHex(SolidHexBox.Text);
            ChangeDesign("solid", () => _design.SolidColor = hex, background: true);
            CheckSwatch(SolidSwatches, hex);
        }
    }

    private void DriftToggle_Changed(object sender, RoutedEventArgs e) =>
        ChangeDesign("drift", () => _design.Drift = DriftToggle.IsChecked == true, background: false);

    // ----- Footer -----

    private void FullPreview_Click(object sender, RoutedEventArgs e)
    {
        var options = _baseOptions.Clone();
        options.Style = SaverStyle.Custom;
        options.Design = _design.Clone();
        SaverLauncher.ShowFullScreen(options);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ModernSaverOptions.SaveDesign(_design);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            FooterText.Text = $"Couldn't save your design: {ex.Message}";
            return;
        }

        Saved = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    // ----- Helpers -----

    private string? PickPicture()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose a picture",
            Filter = "Pictures|*.jpg;*.jpeg;*.jfif;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic;*.heif|All files|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };

        if (dialog.ShowDialog(this) != true)
        {
            return null;
        }

        if (PictureLoader.TryLoad(dialog.FileName, new Size(64, 64)) is null)
        {
            FooterText.Text = "That file couldn't be opened as a picture. Try a JPG or PNG.";
            return null;
        }

        try
        {
            return SaverDesign.KeepPicture(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            FooterText.Text = $"Couldn't use that picture: {ex.Message}";
            return null;
        }
    }

    private void BuildThemeSwatches()
    {
        foreach (var colors in Enum.GetValues<SaverColors>())
        {
            var (_, glows) = SaverScene.GetPalette(colors);
            var brush = new LinearGradientBrush(glows[0], glows[1], 45);
            brush.GradientStops.Insert(1, new GradientStop(glows[2], 0.5));
            brush.Freeze();

            var swatch = new RadioButton
            {
                GroupName = "Theme",
                Style = (Style)FindResource("ColorSwatch"),
                Background = brush,
                Tag = colors,
                ToolTip = colors.ToString(),
            };
            AutomationPropertiesHelper(swatch, colors + " colors");
            swatch.Checked += (_, _) => ChangeDesign("theme", () => _design.Colors = colors, background: true);
            ThemeSwatches.Children.Add(swatch);
        }
    }

    private void BuildColorSwatches(Panel host, string group, Action<string> picked)
    {
        foreach (var hex in SwatchColors)
        {
            var swatch = new RadioButton
            {
                GroupName = group,
                Style = (Style)FindResource("ColorSwatch"),
                Background = DesignRenderer.BrushFrom(hex, Colors.White),
                Tag = hex,
                ToolTip = hex,
                Width = 32,
                Height = 32,
            };
            AutomationPropertiesHelper(swatch, "Color " + hex);
            swatch.Checked += (_, _) =>
            {
                if (!_loading)
                {
                    picked(hex);
                    if (host == ItemSwatches)
                    {
                        ItemHexBox.Text = hex;
                    }
                    else
                    {
                        SolidHexBox.Text = hex;
                    }
                }
            };
            host.Children.Add(swatch);
        }
    }

    private void CheckSwatch(Panel host, string hex)
    {
        var wasLoading = _loading;
        _loading = true;
        foreach (var swatch in host.Children.OfType<RadioButton>())
        {
            swatch.IsChecked = string.Equals((string)swatch.Tag, hex, StringComparison.OrdinalIgnoreCase);
        }

        _loading = wasLoading;
    }

    private static void AutomationPropertiesHelper(DependencyObject element, string name) =>
        System.Windows.Automation.AutomationProperties.SetName(element, name);

    private static string NormalizeHex(string text)
    {
        var hex = text.Trim().ToUpperInvariant();
        return hex.StartsWith('#') ? hex : "#" + hex;
    }

    /// <summary>A short list of good fonts that are actually on this PC, plus whatever a design already uses.</summary>
    private List<string> AvailableFonts()
    {
        var installed = new HashSet<string>(Fonts.SystemFontFamilies.Select(f => f.Source), StringComparer.OrdinalIgnoreCase);
        var fonts = PreferredFonts
            .Where(f => installed.Contains(f) || f == "Segoe UI Variable Display")
            .ToList();
        foreach (var used in _design.Items.Where(i => i.IsText).Select(i => i.Font))
        {
            if (!fonts.Contains(used, StringComparer.OrdinalIgnoreCase))
            {
                fonts.Add(used);
            }
        }

        return fonts;
    }
}
