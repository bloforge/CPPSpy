using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using CppSpy.App.AssetViews;
using CppSpy.App.Controls;
using CppSpy.App.Dialogs;
using CppSpy.Core;
using CppSpy.Core.Assets;
using CppSpy.Core.Il2Cpp;
using Microsoft.Win32;

namespace CppSpy.App.Documents;

public sealed class AssetBrowserDocument : UserControl, IDocumentView, IDisposable
{
    private const string AllTypes = "all types";
    private const string AllFiles = "all files";
    private const int StatsBatch = 64;

    private static readonly Brush ChangedRowBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xC1, 0x07));

    private readonly AssetCatalog _catalog;
    private readonly Func<Il2CppProgram?> _program;
    private readonly Action<AssetRow> _openHierarchy;
    private readonly Button _hierarchy = new() { Content = "hierarchy", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 2, 8, 2) };
    private readonly Button _references = new() { Content = "references", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 2, 8, 2) };
    private IReadOnlyList<AssetRow>? _referenceRows;
    private int _referenceGeneration;
    private readonly IReadOnlyList<AssetRow> _source;
    private readonly StackPanel _categoryBar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 4, 4, 0) };
    private readonly Dictionary<string, ToggleButton> _categoryButtons = new(StringComparer.Ordinal);
    private string _category = AssetCategory.All;
    private readonly ToggleButton _thumbnailToggle = new() { Content = "thumbnails", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 2, 8, 2), IsChecked = true };
    private readonly ListBox _thumbnails = CreateThumbnailList();
    private readonly AssetThumbnails _thumbLoader;
    private IReadOnlyList<AssetThumbnail> _thumbItems = [];
    private int _thumbGeneration;
    private bool _thumbScheduled;
    private readonly Slider _thumbSize = new() { Minimum = 64, Maximum = 256, Value = 128, Width = 140, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) };
    private AssetThumbnail? _hovered;
    private readonly Dictionary<AssetRow, AssetLine> _lines = new(ReferenceEqualityComparer.Instance);
    private readonly List<DataGridColumn> _soundColumns = [];
    private readonly List<DataGridColumn> _modelColumns = [];
    private CancellationTokenSource? _statsCancel;
    private CancellationTokenSource? _exportCancel;
    private readonly Button _cancelExport = new() { Content = "cancel export", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 2, 8, 2), Visibility = Visibility.Collapsed };
    private readonly TextBox _filter = new() { Width = 240, Margin = new Thickness(0, 0, 8, 0) };
    private readonly ComboBox _type = new() { Width = 180, Margin = new Thickness(0, 0, 8, 0) };
    private readonly ComboBox _file = new() { Width = 170, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBox _minSize = new() { Width = 64, Margin = new Thickness(4, 0, 4, 0) };
    private readonly TextBox _maxSize = new() { Width = 64, Margin = new Thickness(4, 0, 8, 0) };
    private readonly Button _export = new() { Content = "export \u25BE", Padding = new Thickness(8, 2, 8, 2) };
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly DataGrid _grid = new();
    private readonly Button _changes = new() { Content = "changes (0)", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBox _preview = new();
    private readonly ContentControl _viewer = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly ColumnDefinition _viewerColumn = new() { Width = new GridLength(0) };
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly AssetEditSession _edits = new();
    private readonly IReadOnlySet<string> _loadedPaths;
    private readonly string? _archivePath;
    private int _previewGeneration;

    public AssetBrowserDocument(string title, AssetCatalog catalog, Func<Il2CppProgram?> program, Action<AssetRow> openHierarchy, IReadOnlySet<string> loadedPaths, MonoScriptInfo? script = null, string? archivePath = null)
    {
        _catalog = catalog;
        _program = program;
        _openHierarchy = openHierarchy;
        _loadedPaths = loadedPaths;
        _archivePath = archivePath;
        _source = script is null ? catalog.Rows : ScriptLinks.RowsOf(catalog.Rows, script);
        _thumbLoader = new AssetThumbnails(catalog);
        Title = script is null ? title : $"{script.ClassName} assets";
        Key = script is null ? $"assets:{title}" : $"assets:{title}:{script.Namespace}.{script.ClassName}";
        BuildLayout();
        ApplyFilter();
    }

    public string Key { get; }

    public string Title { get; }

    public event Action<MonoScriptInfo>? OpenClassRequested;

    public void RefreshContent() { }

    private void BuildLayout()
    {
        var toolbar = new DockPanel { LastChildFill = true, Margin = new Thickness(4) };
        DockPanel.SetDock(_filter, Dock.Left);
        DockPanel.SetDock(_type, Dock.Left);
        DockPanel.SetDock(_hierarchy, Dock.Left);
        DockPanel.SetDock(_references, Dock.Left);
        DockPanel.SetDock(_export, Dock.Right);
        toolbar.Children.Add(_filter);
        toolbar.Children.Add(_type);
        var sizes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 0) };
        sizes.Children.Add(new TextBlock { Text = "size kb", VerticalAlignment = VerticalAlignment.Center });
        sizes.Children.Add(_minSize);
        sizes.Children.Add(new TextBlock { Text = "to", VerticalAlignment = VerticalAlignment.Center });
        sizes.Children.Add(_maxSize);
        DockPanel.SetDock(_file, Dock.Left);
        DockPanel.SetDock(sizes, Dock.Left);
        toolbar.Children.Add(_file);
        toolbar.Children.Add(sizes);
        DockPanel.SetDock(_thumbnailToggle, Dock.Left);
        toolbar.Children.Add(_thumbnailToggle);
        toolbar.Children.Add(_hierarchy);
        toolbar.Children.Add(_references);
        DockPanel.SetDock(_cancelExport, Dock.Right);
        toolbar.Children.Add(_cancelExport);
        DockPanel.SetDock(_changes, Dock.Right);
        toolbar.Children.Add(_changes);
        toolbar.Children.Add(_export);
        toolbar.Children.Add(_status);

        _type.Items.Add(AllTypes);
        foreach (var typeName in _catalog.Rows.Select(r => r.TypeName).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal))
            _type.Items.Add(typeName);
        _type.SelectedIndex = 0;
        _file.Items.Add(AllFiles);
        foreach (var fileName in _catalog.Rows.Select(r => r.File).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal))
            _file.Items.Add(fileName);
        _file.SelectedIndex = 0;
        BuildCategories();
        _categoryBar.Children.Add(new TextBlock { Text = "thumbnail size", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) });
        _categoryBar.Children.Add(_thumbSize);
        _thumbSize.ValueChanged += (_, _) => ApplyThumbSide();
        _thumbnails.PreviewMouseMove += (_, e) => ShowHover(e.OriginalSource as DependencyObject);

        _grid.IsReadOnly = true;
        _grid.AutoGenerateColumns = false;
        _grid.SelectionMode = DataGridSelectionMode.Extended;
        _grid.Columns.Add(new DataGridTextColumn { Header = "file", Binding = new System.Windows.Data.Binding("Row.File") { Converter = ShortNameConverter.Instance }, Width = new DataGridLength(3, DataGridLengthUnitType.Star) });
        _grid.Columns.Add(new DataGridTextColumn { Header = "path id", Binding = new System.Windows.Data.Binding("Row.Object.PathId"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _grid.Columns.Add(new DataGridTextColumn { Header = "type", Binding = new System.Windows.Data.Binding("Row.TypeName"), Width = new DataGridLength(1.5, DataGridLengthUnitType.Star) });
        _grid.Columns.Add(new DataGridTextColumn { Header = "name", Binding = new System.Windows.Data.Binding("Row.Name") { Converter = ShortNameConverter.Instance }, Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
        _grid.Columns.Add(new DataGridTextColumn { Header = "script", Binding = new System.Windows.Data.Binding("Row.ScriptName"), Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
        _grid.Columns.Add(new DataGridTextColumn { Header = "size", Binding = new System.Windows.Data.Binding("Row.Object.Size"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _soundColumns.Add(StatColumn("length", nameof(AssetLine.Length), "{0:0.00} s"));
        _soundColumns.Add(StatColumn("channels", nameof(AssetLine.Channels), null));
        _soundColumns.Add(StatColumn("frequency", nameof(AssetLine.Frequency), "{0} Hz"));
        _soundColumns.Add(StatColumn("codec", nameof(AssetLine.Codec), null));
        _modelColumns.Add(StatColumn("vertices", nameof(AssetLine.Vertices), "{0:N0}"));
        _modelColumns.Add(StatColumn("triangles", nameof(AssetLine.Triangles), "{0:N0}"));
        foreach (var column in _soundColumns.Concat(_modelColumns)) _grid.Columns.Add(column);
        _grid.SelectionChanged += (_, _) => { ShowPreview(); SyncThumbnailSelection(); };
        _thumbnails.SelectionChanged += (_, _) =>
        {
            if (_thumbnails.SelectedItem is AssetThumbnail item && !ReferenceEquals(RowOf(_grid.SelectedItem), item.Row)) _grid.SelectedItem = LineFor(item.Row);
        };
        _thumbnails.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => ScheduleVisibleThumbnails()));
        _thumbnails.SizeChanged += (_, _) => ScheduleVisibleThumbnails();
        _thumbnailToggle.Click += (_, _) => ApplyFilter();
        _changes.Click += (_, _) => ShowChanges();
        _grid.LoadingRow += (_, e) => MarkRow(e.Row);
        _grid.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(_grid, e.OriginalSource as DependencyObject) is DataGridRow row) row.IsSelected = true;
        };
        var openClass = MenuEntry("Open Class", () => { if (SelectedRow() is { } selected && ScriptLinks.ScriptOfRow(selected) is { } selectedScript) OpenClassRequested?.Invoke(selectedScript); });
        var menu = new ContextMenu();
        menu.Items.Add(openClass);
        var actions = AssetViewRegistry.Actions.Select(action => (Action: action, Item: MenuEntry(action.Header, async () => await action.RunAsync(ActionContext())))).ToList();
        foreach (var (_, item) in actions) menu.Items.Add(item);
        menu.Opened += (_, _) =>
        {
            openClass.IsEnabled = SelectedRow() is { } selected && ScriptLinks.ScriptOfRow(selected) is not null;
            var rows = SelectedRows();
            foreach (var (action, item) in actions)
            {
                bool shown = action is IEditSaveAction ? _edits.Count > 0 && action.CanRun(rows) : rows.Count > 0 && action.CanRun(rows);
                item.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            }
        };
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry("Replace from File...", async () => await ReplaceFromFileAsync()));
        menu.Items.Add(MenuEntry("Edit Text...", async () => await EditTextAsync()));
        menu.Items.Add(MenuEntry("Edit Script Values...", async () => await EditScriptValuesAsync()));
        menu.Items.Add(MenuEntry("Undo Change", UndoChange));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry("Save Edited File...", async () => await SaveEditsAsync()));
        _grid.ContextMenu = menu;

        _preview.IsReadOnly = true;
        _preview.FontFamily = new FontFamily("Consolas");
        _preview.TextWrapping = TextWrapping.NoWrap;
        _preview.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _preview.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;

        var splitter = new GridSplitter { Height = 5, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent };
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
        var top = new StackPanel();
        top.Children.Add(_categoryBar);
        top.Children.Add(toolbar);
        Grid.SetRow(top, 0);
        Grid.SetRow(_grid, 1);
        Grid.SetRow(_thumbnails, 1);
        Grid.SetRow(splitter, 2);
        var previewRow = new Grid();
        previewRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        previewRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        previewRow.ColumnDefinitions.Add(_viewerColumn);
        var viewerSplitter = new GridSplitter { Width = 5, HorizontalAlignment = HorizontalAlignment.Center, Background = Brushes.Transparent };
        Grid.SetColumn(viewerSplitter, 1);
        Grid.SetColumn(_viewer, 2);
        previewRow.Children.Add(_preview);
        previewRow.Children.Add(viewerSplitter);
        previewRow.Children.Add(_viewer);
        Grid.SetRow(previewRow, 3);
        layout.Children.Add(top);
        layout.Children.Add(_grid);
        layout.Children.Add(_thumbnails);
        layout.Children.Add(splitter);
        layout.Children.Add(previewRow);
        Content = layout;

        _filter.TextChanged += (_, _) => { _debounce.Stop(); _debounce.Start(); };
        _type.SelectionChanged += (_, _) => { ResetReferences(); ApplyFilter(); };
        _file.SelectionChanged += (_, _) => { ResetReferences(); ApplyFilter(); };
        _minSize.TextChanged += (_, _) => { _debounce.Stop(); _debounce.Start(); };
        _maxSize.TextChanged += (_, _) => { _debounce.Stop(); _debounce.Start(); };
        _filter.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape) _filter.Text = string.Empty;
            else if (e.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Down) FocusList();
            else return;
            e.Handled = true;
        };
        PreviewKeyDown += (_, e) => HandleShortcut(e);
        _hierarchy.Click += (_, _) => OpenSelectedHierarchy();
        _references.Click += async (_, _) => await ToggleReferencesAsync();
        var exportMenu = new ContextMenu { PlacementTarget = _export, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        exportMenu.Items.Add(MenuEntry("Selected as Pictures, Sounds, Models and Fonts...", async () => await ExportConvertedAsync()));
        exportMenu.Items.Add(MenuEntry("All Shown as Pictures, Sounds, Models and Fonts...", async () => await ExportShownAsync()));
        exportMenu.Items.Add(MenuEntry("Selected as JSON...", async () => await ExportJsonAsync()));
        exportMenu.Items.Add(MenuEntry("Selected as Raw Data...", async () => await ExportSelectedAsync()));
        exportMenu.Items.Add(new Separator());
        exportMenu.Items.Add(MenuEntry("All Files in the Bundles...", async () => await ExportBundlesAsync()));
        _export.Click += (_, _) => exportMenu.IsOpen = true;
        _cancelExport.Click += (_, _) => _exportCancel?.Cancel();
        _debounce.Tick += (_, _) => { _debounce.Stop(); ResetReferences(); ApplyFilter(); };
    }

    private void ApplyFilter()
    {
        string? typeName = _type.SelectedItem is string selected && selected != AllTypes ? selected : null;
        string? fileName = _file.SelectedItem is string chosenFile && chosenFile != AllFiles ? chosenFile : null;
        var query = new AssetQuery(_filter.Text, _category, typeName, fileName,
            AssetQuery.ParseKilobytes(_minSize.Text, 0), AssetQuery.ParseKilobytes(_maxSize.Text, long.MaxValue));
        var shown = _referenceRows ?? query.Apply(_source);
        bool thumbnails = _category == AssetCategory.Pictures && _thumbnailToggle.IsChecked == true && _referenceRows is null;
        _thumbnailToggle.IsEnabled = _category == AssetCategory.Pictures;
        _grid.Visibility = thumbnails ? Visibility.Collapsed : Visibility.Visible;
        _thumbnails.Visibility = thumbnails ? Visibility.Visible : Visibility.Collapsed;
        var lines = shown.Select(LineFor).ToList();
        _grid.ItemsSource = lines;
        foreach (var column in _soundColumns) column.Visibility = _category == AssetCategory.Sounds ? Visibility.Visible : Visibility.Collapsed;
        foreach (var column in _modelColumns) column.Visibility = _category == AssetCategory.Models ? Visibility.Visible : Visibility.Collapsed;
        ShowThumbnails(shown, thumbnails);
        StartStats(lines);
        _status.Text = $"{shown.Count:N0} of {_source.Count:N0} objects" +
                       (_catalog.Skipped.Count > 0 ? $"; {_catalog.Skipped.Count:N0} file(s) could not be read" : string.Empty);
    }

    private AssetLine LineFor(AssetRow row)
    {
        if (!_lines.TryGetValue(row, out var line))
        {
            line = new AssetLine(row);
            _lines[row] = line;
        }
        return line;
    }

    private static AssetRow? RowOf(object? item) => item switch
    {
        AssetLine line => line.Row,
        AssetRow row => row,
        _ => null,
    };

    private static DataGridTextColumn StatColumn(string header, string path, string? format) => new()
    {
        Header = header,
        Binding = new System.Windows.Data.Binding(path) { StringFormat = format },
        Width = new DataGridLength(1, DataGridLengthUnitType.Star),
        Visibility = Visibility.Collapsed,
    };

    private void StartStats(IReadOnlyList<AssetLine> lines)
    {
        _statsCancel?.Cancel();
        _statsCancel = null;
        string? kind = _category switch
        {
            AssetCategory.Sounds => "AudioClip",
            AssetCategory.Models => "Mesh",
            _ => null,
        };
        if (kind is null) return;
        var pending = lines.Where(line => line.Row.TypeName == kind && !line.HasStats).ToList();
        if (pending.Count == 0) return;
        var cancel = new CancellationTokenSource();
        _statsCancel = cancel;
        _ = ReadStatsAsync(pending, kind, cancel.Token);
    }

    private async Task ReadStatsAsync(List<AssetLine> pending, string kind, CancellationToken token)
    {
        int done = 0;
        try
        {
            for (int start = 0; start < pending.Count; start += StatsBatch)
            {
                var batch = pending.GetRange(start, Math.Min(StatsBatch, pending.Count - start));
                var results = await Task.Run(() => batch.Select(line => ReadStats(line, kind)).ToList(), token);
                if (token.IsCancellationRequested) return;
                foreach (var (line, read) in results)
                {
                    read(line);
                    done++;
                }
                _status.Text = $"reading {kind} details: {done:N0} of {pending.Count:N0}";
            }
            if (!token.IsCancellationRequested) _status.Text = $"read {done:N0} {kind} detail(s)";
        }
        catch (OperationCanceledException)
        {
        }
    }

    private (AssetLine Line, Action<AssetLine> Apply) ReadStats(AssetLine line, string kind)
    {
        try
        {
            if (kind == "AudioClip")
            {
                var sound = AssetStats.ReadSound(line.Row);
                return (line, target => { if (sound.IsOk) target.SetSound(sound.Value!); else target.MarkUnreadable(); });
            }
            var model = AssetStats.ReadModel(line.Row, _catalog.Streams);
            return (line, target => { if (model.IsOk) target.SetModel(model.Value!); else target.MarkUnreadable(); });
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException or OverflowException or InvalidOperationException)
        {
            return (line, target => target.MarkUnreadable());
        }
    }

    private void ShowThumbnails(IReadOnlyList<AssetRow> shown, bool enabled)
    {
        _thumbGeneration++;
        _thumbLoader.Clear();
        _thumbItems = enabled ? shown.Select(row => new AssetThumbnail(row) { Side = (int)_thumbSize.Value }).ToList() : Array.Empty<AssetThumbnail>();
        _thumbnails.ItemsSource = enabled ? _thumbItems : null;
        if (!enabled) return;
        ApplyThumbSide();
    }

    private void ApplyThumbSide()
    {
        int side = (int)_thumbSize.Value;
        foreach (var item in _thumbItems) item.Side = side;
        if (FindPanel(_thumbnails) is { } panel)
        {
            panel.ItemWidth = side + 16;
            panel.ItemHeight = side + 56;
        }
        ScheduleVisibleThumbnails();
    }

    private static VirtualWrapPanel? FindPanel(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is VirtualWrapPanel panel) return panel;
            if (FindPanel(child) is { } found) return found;
        }
        return null;
    }

    private static ListBox CreateThumbnailList() => (ListBox)XamlReader.Parse("""
        <ListBox xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                 xmlns:c="clr-namespace:CppSpy.App.Controls;assembly=CppSpy"
                 Visibility="Collapsed" Background="Transparent" BorderThickness="0"
                 VirtualizingPanel.IsVirtualizing="True" VirtualizingPanel.VirtualizationMode="Recycling"
                 ScrollViewer.CanContentScroll="True" ScrollViewer.HorizontalScrollBarVisibility="Disabled">
          <ListBox.ItemsPanel>
            <ItemsPanelTemplate>
              <c:VirtualWrapPanel />
            </ItemsPanelTemplate>
          </ListBox.ItemsPanel>
          <ListBox.ItemTemplate>
            <DataTemplate>
              <StackPanel Width="{Binding Frame}" Margin="4">
                <Border Width="{Binding Side}" Height="{Binding Side}" Background="#22808080">
                  <Image Source="{Binding Picture}" Stretch="Uniform" />
                </Border>
                <TextBlock Text="{Binding Caption}" TextTrimming="CharacterEllipsis" HorizontalAlignment="Center" />
                <TextBlock Text="{Binding Detail}" Opacity="0.6" TextTrimming="CharacterEllipsis" HorizontalAlignment="Center" />
              </StackPanel>
            </DataTemplate>
          </ListBox.ItemTemplate>
        </ListBox>
        """);

    private void ShowHover(DependencyObject? source)
    {
        if (ItemsControl.ContainerFromElement(_thumbnails, source) is not ListBoxItem { Content: AssetThumbnail item }) return;
        if (ReferenceEquals(item, _hovered)) return;
        _hovered = item;
        _status.Text = item.Info ?? $"{item.Row.Name}  {item.Row.TypeName}  {AssetThumbnails.SizeText(item.Row.Object.Size)}";
    }

    private void ScheduleVisibleThumbnails()
    {
        if (_thumbScheduled) return;
        _thumbScheduled = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _thumbScheduled = false;
            RequestVisibleThumbnails();
        });
    }

    private void RequestVisibleThumbnails()
    {
        if (_thumbnails.Visibility != Visibility.Visible) return;
        var viewport = new Rect(0, 0, _thumbnails.ActualWidth, _thumbnails.ActualHeight);
        var visible = new List<AssetThumbnail>();
        foreach (var item in _thumbItems)
        {
            bool inView = ItemBounds(item) is { } bounds && bounds.IntersectsWith(viewport);
            item.InView = inView;
            if (inView) visible.Add(item);
        }
        _thumbLoader.Replace(visible);
    }

    private Rect? ItemBounds(AssetThumbnail item)
    {
        if (_thumbnails.ItemContainerGenerator.ContainerFromItem(item) is not FrameworkElement element || !element.IsVisible) return null;
        return element.TransformToAncestor(_thumbnails).TransformBounds(new Rect(new Point(0, 0), element.RenderSize));
    }

    private void SyncThumbnailSelection()
    {
        if (_thumbnails.Visibility != Visibility.Visible || RowOf(_grid.SelectedItem) is not { } row) return;
        if (_thumbnails.SelectedItem is AssetThumbnail current && ReferenceEquals(current.Row, row)) return;
        int index = -1;
        for (int i = 0; i < _thumbItems.Count && index < 0; i++)
            if (ReferenceEquals(_thumbItems[i].Row, row)) index = i;
        _thumbnails.SelectedItem = index < 0 ? null : _thumbItems[index];
        if (index >= 0) FindPanel(_thumbnails)?.ShowIndex(index);
    }

    private void BuildCategories()
    {
        var counts = AssetCategory.Counts(_source);
        _category = AssetCategory.Initial(counts);
        foreach (var name in AssetCategory.Order.Append(AssetCategory.All))
        {
            int count = counts[name];
            var button = new ToggleButton
            {
                Content = $"{name} {count:N0}",
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 0, 4, 0),
                IsEnabled = count > 0 || name == AssetCategory.All,
                IsChecked = name == _category,
            };
            string category = name;
            button.Click += (_, _) => SelectCategory(category);
            _categoryButtons[name] = button;
            _categoryBar.Children.Add(button);
        }
    }

    private void SelectCategory(string category)
    {
        _category = category;
        foreach (var (name, button) in _categoryButtons) button.IsChecked = name == category;
        ResetReferences();
        ApplyFilter();
    }

    private void HandleShortcut(KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == System.Windows.Input.Key.F)
        {
            _filter.Focus();
            _filter.SelectAll();
            e.Handled = true;
            return;
        }
        if (e.Key is < System.Windows.Input.Key.D1 or > System.Windows.Input.Key.D8) return;
        var names = AssetCategory.Order.Append(AssetCategory.All).ToList();
        int index = e.Key - System.Windows.Input.Key.D1;
        if (index >= names.Count || !_categoryButtons[names[index]].IsEnabled) return;
        SelectCategory(names[index]);
        e.Handled = true;
    }

    private void FocusList()
    {
        if (_grid.SelectedItem is null && _grid.Items.Count > 0) _grid.SelectedIndex = 0;
        if (_thumbnails.Visibility == Visibility.Visible) _thumbnails.Focus();
        else _grid.Focus();
    }

    private async void ShowPreview()
    {
        int generation = ++_previewGeneration;
        if (RowOf(_grid.SelectedItem) is not { } row)
        {
            _preview.Text = string.Empty;
            ShowViewer(null);
            return;
        }
        _preview.Text = "loading...";
        ShowViewer(null);
        var program = _program();
        string text = await Task.Run(() => AssetPreview.Describe(row, program));
        if (generation != _previewGeneration) return;
        _preview.Text = text;
        if (AssetViewRegistry.Viewers.FirstOrDefault(viewer => viewer.CanShow(row)) is not { } found) return;
        var created = await found.CreateAsync(new AssetViewContext(row, _catalog, program, SelectRow, () => _grid.Items.OfType<AssetLine>().Select(line => line.Row).ToList()));
        if (generation != _previewGeneration)
        {
            (created.Value as IDisposable)?.Dispose();
            return;
        }
        if (created.IsOk) ShowViewer(created.Value);
        else _preview.Text = text + "\n\npreview: " + created.Error;
    }

    public void Dispose()
    {
        _previewGeneration++;
        ShowViewer(null);
    }

    private void ShowViewer(FrameworkElement? element)
    {
        (_viewer.Content as IDisposable)?.Dispose();
        bool wasHidden = _viewer.Content is null;
        _viewer.Content = element;
        if (element is null) return;
        if (wasHidden && _viewerColumn.Width.Value == 0) _viewerColumn.Width = new GridLength(2, GridUnitType.Star);
    }

    public void SelectRow(AssetRow row)
    {
        if (!_grid.Items.Cast<object>().Any(item => ReferenceEquals(RowOf(item), row)))
        {
            ResetReferences();
            _filter.Text = string.Empty;
            _minSize.Text = string.Empty;
            _maxSize.Text = string.Empty;
            _type.SelectedIndex = 0;
            _file.SelectedIndex = 0;
            SelectCategory(AssetCategory.All);
        }
        _grid.SelectedItem = LineFor(row);
        _grid.ScrollIntoView(LineFor(row));
    }

    private IReadOnlyList<AssetRow> SelectedRows() => _grid.SelectedItems.Cast<object>().Select(RowOf).OfType<AssetRow>().ToList();

    private AssetActionContext ActionContext() =>
        new(Window.GetWindow(this), SelectedRows(), _catalog, _program(), _edits, text => _status.Text = text, () => { MarkRows(); ShowPreview(); }, _archivePath, _loadedPaths);

    private void ResetReferences()
    {
        _referenceRows = null;
        _references.Content = "references";
    }

    private async Task ToggleReferencesAsync()
    {
        if (_referenceRows is not null)
        {
            ResetReferences();
            ApplyFilter();
            return;
        }
        if (RowOf(_grid.SelectedItem) is not { } row)
        {
            _status.Text = "select an object to find what refers to it";
            return;
        }
        int generation = ++_referenceGeneration;
        _status.Text = "finding references...";
        var file = row.Serialized;
        long pathId = row.Object.PathId;
        var referrers = await Task.Run(() => ObjectReferences.Referrers(file, pathId).ToHashSet());
        if (generation != _referenceGeneration) return;
        _referenceRows = _source.Where(r => ReferenceEquals(r.Serialized, file) && referrers.Contains(r.Object)).ToList();
        _references.Content = "all objects";
        _grid.ItemsSource = _referenceRows.Select(LineFor).ToList();
        _status.Text = $"{_referenceRows.Count:N0} object(s) refer to path id {pathId}";
    }

    private void OpenSelectedHierarchy()
    {
        if (RowOf(_grid.SelectedItem) is not { } row)
        {
            _status.Text = "select an object to open the hierarchy of its file";
            return;
        }
        _openHierarchy(row);
    }

    private static MenuItem MenuEntry(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    private AssetRow? SelectedRow() => RowOf(_grid.SelectedItem);

    private void MarkRow(DataGridRow row) =>
        row.Background = row.Item is AssetLine line && _edits.IsChanged(line.Row) ? ChangedRowBrush : Brushes.Transparent;

    private void MarkRows()
    {
        _grid.Items.Refresh();
        _changes.Content = $"changes ({_edits.Count:N0})";
    }

    public bool HasUnsavedChanges => _edits.Count > 0;

    private void ShowChanges()
    {
        var dialog = new ChangesDialog(
            Window.GetWindow(this),
            () => _edits.Changes,
            row => { _edits.Undo(row); Changed($"undid the change to {row.Name}"); },
            () => { _edits.UndoAll(); Changed("undid all changes"); },
            SelectRow);
        dialog.ShowDialog();
    }

    private void Changed(string status)
    {
        MarkRows();
        _status.Text = $"{status}; {_edits.Count:N0} change(s), not saved";
        _changes.Content = $"changes ({_edits.Count:N0})";
    }

    private async Task ReplaceFromFileAsync()
    {
        if (SelectedRow() is not { } row)
        {
            _status.Text = "select an object first";
            return;
        }
        var dialog = new OpenFileDialog { Title = "Choose the file to put in place of this object" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        string path = dialog.FileName;
        var read = await Task.Run(() => ReadBytes(path));
        if (!read.IsOk)
        {
            _status.Text = read.Error!;
            return;
        }
        _edits.Stage(row, read.Value!, "file");
        Changed($"replaced {row.Name} with {Path.GetFileName(path)}");
    }

    private static Result<byte[]> ReadBytes(string path)
    {
        try
        {
            return Result<byte[]>.Ok(File.ReadAllBytes(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<byte[]>.Fail($"cannot read {Path.GetFileName(path)}: {exception.Message}");
        }
    }

    private async Task EditTextAsync()
    {
        if (SelectedRow() is not { } row)
        {
            _status.Text = "select an object first";
            return;
        }
        if (row.TypeName != "TextAsset")
        {
            _status.Text = "only TextAsset objects have text to edit";
            return;
        }
        var current = await Task.Run(() => row.Serialized.TextAssetBytes(row.Object));
        if (!current.IsOk)
        {
            _status.Text = current.Error!;
            return;
        }
        if (!TextAssetContent.IsText(current.Value!))
        {
            _status.Text = $"{row.Name} holds binary data, not text; use replace from file";
            return;
        }
        string? text = MultilineDialog.Ask(Window.GetWindow(this), "Edit text asset", $"Text of {row.Name}:",
            Encoding.UTF8.GetString(current.Value!), "starts from the original text; saved as UTF-8");
        if (text is null) return;
        var encoded = AssetEditSession.EncodeText(row, Encoding.UTF8.GetBytes(text));
        if (!encoded.IsOk)
        {
            _status.Text = encoded.Error!;
            return;
        }
        _edits.Stage(row, encoded.Value!, "text");
        Changed($"text of {row.Name} changed");
    }

    private async Task EditScriptValuesAsync()
    {
        if (SelectedRow() is not { } row)
        {
            _status.Text = "select an object first";
            return;
        }
        if (row.TypeName != "MonoBehaviour")
        {
            _status.Text = "only MonoBehaviour objects have script values";
            return;
        }
        if (_program() is not { } program)
        {
            _status.Text = "no il2cpp metadata is loaded, so the fields of the script are not known";
            return;
        }
        var decoded = await Task.Run(() => MonoBehaviourEditor.Decode(row, program));
        if (!decoded.IsOk)
        {
            _status.Text = decoded.Error!;
            return;
        }
        string? json = MultilineDialog.Ask(Window.GetWindow(this), "Edit script values", $"Fields of {row.Name}:",
            MonoBehaviourReader.WriteJson(decoded.Value!), "arrays keep their length; a reference is fileId and pathId");
        if (json is null) return;
        var applied = await Task.Run(() => MonoBehaviourEditor.Apply(row, decoded.Value!, json));
        if (!applied.IsOk)
        {
            _status.Text = applied.Error!;
            return;
        }
        _edits.Stage(row, applied.Value!, "script values");
        Changed($"values of {row.Name} changed");
    }

    private void UndoChange()
    {
        if (SelectedRow() is not { } row) return;
        _status.Text = _edits.Undo(row) ? $"undid the change to {row.Name}" : "this object has no change";
        Changed(_status.Text);
    }

    private async Task SaveEditsAsync() => await AssetSaves.SaveFilesAsync(ActionContext());

    private async Task ExportShownAsync()
    {
        var shown = _grid.ItemsSource as IEnumerable<AssetLine> ?? [];
        var rows = shown.Select(line => line.Row).Where(row => AssetBatchExport.FolderFor(row).Length > 0).ToList();
        if (rows.Count == 0)
        {
            _status.Text = "nothing shown can be exported; pictures, sounds, models, fonts and text assets can";
            return;
        }
        var dialog = new OpenFolderDialog { Title = "Choose a folder for the exported files" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        string folder = dialog.FolderName;
        var cancel = new CancellationTokenSource();
        _exportCancel = cancel;
        _export.IsEnabled = false;
        _cancelExport.Visibility = Visibility.Visible;
        var progress = new Progress<int>(done => _status.Text = $"exporting {done:N0} of {rows.Count:N0}...");
        AssetBatchExport.Summary summary;
        try
        {
            summary = await Task.Run(() => AssetBatchExport.Run(rows, _catalog, folder, progress, cancel.Token));
        }
        finally
        {
            _exportCancel = null;
            cancel.Dispose();
            _export.IsEnabled = true;
            _cancelExport.Visibility = Visibility.Collapsed;
        }
        _status.Text = summary.Cancelled
            ? $"cancelled after {summary.Attempted:N0} of {rows.Count:N0}; {summary.Written:N0} written"
            : $"exported {summary.Written:N0} of {rows.Count:N0} object(s)";
        if (summary.Failures.Count == 0) return;
        _status.Text += $"; {summary.Failures.Count:N0} failed";
        var lines = summary.Failures.Take(12).Select(failure => $"{failure.Name}: {failure.Reason}").ToList();
        if (summary.Failures.Count > lines.Count) lines.Add($"and {summary.Failures.Count - lines.Count:N0} more");
        if (summary.ReportPath is not null) lines.Add($"full list: {PathDisplay.Mask(summary.ReportPath)}");
        MessageBox.Show(Window.GetWindow(this), string.Join("\n", lines), "Some objects were not exported", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private async Task ExportBundlesAsync()
    {
        if (_catalog.Bundles.Count == 0)
        {
            _status.Text = "no bundles in this file";
            return;
        }
        var dialog = new OpenFolderDialog { Title = "Choose a folder for the bundle files" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        string folder = dialog.FolderName;
        _status.Text = "exporting bundle files...";
        var result = await Task.Run(() => BundleExporter.ExportAll(_catalog.Bundles, folder));
        _status.Text = result.IsOk ? $"exported {result.Value:N0} bundle file(s)" : result.Error!;
    }

    private async Task ExportSelectedAsync()
    {
        var rows = SelectedRows();
        if (rows.Count == 0)
        {
            _status.Text = "select one or more objects to export";
            return;
        }
        var dialog = new OpenFolderDialog { Title = "Choose a folder for the exported objects" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        string folder = dialog.FolderName;
        _status.Text = $"exporting {rows.Count:N0} object(s)...";
        var program = _program();
        var result = await Task.Run(() => AssetExporter.ExportAll(rows, folder, program));
        _status.Text = result.IsOk ? $"exported {result.Value:N0} of {rows.Count:N0} object(s)" : result.Error!;
    }

    private async Task ExportConvertedAsync()
    {
        var rows = SelectedRows().Where(AssetExporter.CanConvert).ToList();
        if (rows.Count == 0)
        {
            _status.Text = "select textures, sounds, meshes, fonts or text assets to export";
            return;
        }
        var dialog = new OpenFolderDialog { Title = "Choose a folder for the exported files" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        string folder = dialog.FolderName;
        _status.Text = $"exporting {rows.Count:N0} object(s)...";
        var result = await Task.Run(() => AssetExporter.ExportConverted(rows, folder, _catalog.Streams));
        _status.Text = result.IsOk ? $"exported {result.Value:N0} of {rows.Count:N0} object(s)" : result.Error!;
    }

    private async Task ExportJsonAsync()
    {
        var rows = SelectedRows();
        if (rows.Count == 0)
        {
            _status.Text = "select one or more objects to export";
            return;
        }
        var dialog = new OpenFolderDialog { Title = "Choose a folder for the JSON files" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        string folder = dialog.FolderName;
        _status.Text = $"exporting {rows.Count:N0} object(s) as json...";
        var result = await Task.Run(() => AssetExporter.ExportJson(rows, folder));
        _status.Text = result.IsOk ? $"exported {result.Value:N0} of {rows.Count:N0} object(s) as json" : result.Error!;
    }
}
