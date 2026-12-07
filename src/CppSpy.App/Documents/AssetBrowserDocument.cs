using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CppSpy.Core.Assets;
using CppSpy.Core.Il2Cpp;
using Microsoft.Win32;

namespace CppSpy.App.Documents;

public sealed class AssetBrowserDocument : UserControl, IDocumentView
{
    private const string AllTypes = "all types";

    private readonly AssetCatalog _catalog;
    private readonly Func<Il2CppProgram?> _program;
    private readonly Action<AssetRow> _openHierarchy;
    private readonly Button _hierarchy = new() { Content = "hierarchy", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 2, 8, 2) };
    private readonly Button _references = new() { Content = "references", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 2, 8, 2) };
    private IReadOnlyList<AssetRow>? _referenceRows;
    private int _referenceGeneration;
    private readonly TextBox _filter = new() { Width = 240, Margin = new Thickness(0, 0, 8, 0) };
    private readonly ComboBox _type = new() { Width = 180, Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _export = new() { Content = "export selected...", Padding = new Thickness(8, 2, 8, 2) };
    private readonly Button _exportPng = new() { Content = "export textures as png...", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _exportBundles = new() { Content = "export bundle files...", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly DataGrid _grid = new();
    private readonly TextBox _preview = new();
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private int _previewGeneration;

    public AssetBrowserDocument(string title, AssetCatalog catalog, Func<Il2CppProgram?> program, Action<AssetRow> openHierarchy)
    {
        _catalog = catalog;
        _program = program;
        _openHierarchy = openHierarchy;
        Title = title;
        Key = $"assets:{title}";
        BuildLayout();
        _grid.ItemsSource = catalog.Rows;
        ApplyFilter();
    }

    public string Key { get; }

    public string Title { get; }

    public void RefreshContent() { }

    private void BuildLayout()
    {
        var toolbar = new DockPanel { LastChildFill = true, Margin = new Thickness(4) };
        DockPanel.SetDock(_filter, Dock.Left);
        DockPanel.SetDock(_type, Dock.Left);
        DockPanel.SetDock(_hierarchy, Dock.Left);
        DockPanel.SetDock(_references, Dock.Left);
        DockPanel.SetDock(_export, Dock.Right);
        DockPanel.SetDock(_exportPng, Dock.Right);
        DockPanel.SetDock(_exportBundles, Dock.Right);
        toolbar.Children.Add(_filter);
        toolbar.Children.Add(_type);
        toolbar.Children.Add(_hierarchy);
        toolbar.Children.Add(_references);
        toolbar.Children.Add(_export);
        toolbar.Children.Add(_exportPng);
        toolbar.Children.Add(_exportBundles);
        toolbar.Children.Add(_status);

        _type.Items.Add(AllTypes);
        foreach (var typeName in _catalog.Rows.Select(r => r.TypeName).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal))
            _type.Items.Add(typeName);
        _type.SelectedIndex = 0;

        _grid.IsReadOnly = true;
        _grid.AutoGenerateColumns = false;
        _grid.SelectionMode = DataGridSelectionMode.Extended;
        _grid.Columns.Add(new DataGridTextColumn { Header = "file", Binding = new System.Windows.Data.Binding(nameof(AssetRow.File)), Width = new DataGridLength(3, DataGridLengthUnitType.Star) });
        _grid.Columns.Add(new DataGridTextColumn { Header = "path id", Binding = new System.Windows.Data.Binding("Object.PathId"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _grid.Columns.Add(new DataGridTextColumn { Header = "type", Binding = new System.Windows.Data.Binding(nameof(AssetRow.TypeName)), Width = new DataGridLength(1.5, DataGridLengthUnitType.Star) });
        _grid.Columns.Add(new DataGridTextColumn { Header = "name", Binding = new System.Windows.Data.Binding(nameof(AssetRow.Name)), Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
        _grid.Columns.Add(new DataGridTextColumn { Header = "script", Binding = new System.Windows.Data.Binding(nameof(AssetRow.ScriptName)), Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
        _grid.Columns.Add(new DataGridTextColumn { Header = "size", Binding = new System.Windows.Data.Binding("Object.Size"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _grid.SelectionChanged += (_, _) => ShowPreview();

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
        Grid.SetRow(toolbar, 0);
        Grid.SetRow(_grid, 1);
        Grid.SetRow(splitter, 2);
        Grid.SetRow(_preview, 3);
        layout.Children.Add(toolbar);
        layout.Children.Add(_grid);
        layout.Children.Add(splitter);
        layout.Children.Add(_preview);
        Content = layout;

        _filter.TextChanged += (_, _) => { _debounce.Stop(); _debounce.Start(); };
        _type.SelectionChanged += (_, _) => { ResetReferences(); ApplyFilter(); };
        _hierarchy.Click += (_, _) => OpenSelectedHierarchy();
        _references.Click += async (_, _) => await ToggleReferencesAsync();
        _export.Click += async (_, _) => await ExportSelectedAsync();
        _debounce.Tick += (_, _) => { _debounce.Stop(); ResetReferences(); ApplyFilter(); };
        _exportPng.Click += async (_, _) => await ExportTexturesAsPngAsync();
        _exportBundles.Click += async (_, _) => await ExportBundlesAsync();
    }

    private void ApplyFilter()
    {
        string? typeName = _type.SelectedItem is string selected && selected != AllTypes ? selected : null;
        var shown = _referenceRows ?? AssetCatalog.Filter(_catalog.Rows, _filter.Text, typeName);
        _grid.ItemsSource = shown;
        _status.Text = $"{shown.Count:N0} of {_catalog.Rows.Count:N0} objects" +
                       (_catalog.Skipped.Count > 0 ? $"; {_catalog.Skipped.Count:N0} file(s) could not be read" : string.Empty);
    }

    private async void ShowPreview()
    {
        int generation = ++_previewGeneration;
        if (_grid.SelectedItem is not AssetRow row)
        {
            _preview.Text = string.Empty;
            return;
        }
        _preview.Text = "loading...";
        var program = _program();
        string text = await Task.Run(() => AssetPreview.Describe(row, program));
        if (generation == _previewGeneration) _preview.Text = text;
    }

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
        if (_grid.SelectedItem is not AssetRow row)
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
        _referenceRows = _catalog.Rows.Where(r => ReferenceEquals(r.Serialized, file) && referrers.Contains(r.Object)).ToList();
        _references.Content = "all objects";
        _grid.ItemsSource = _referenceRows;
        _status.Text = $"{_referenceRows.Count:N0} object(s) refer to path id {pathId}";
    }

    private void OpenSelectedHierarchy()
    {
        if (_grid.SelectedItem is not AssetRow row)
        {
            _status.Text = "select an object to open the hierarchy of its file";
            return;
        }
        _openHierarchy(row);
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
        var rows = _grid.SelectedItems.Cast<AssetRow>().ToList();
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
        _status.Text = result.IsOk ? $"exported {result.Value:N0} object(s)" : result.Error!;
    }

    private async Task ExportTexturesAsPngAsync()
    {
        var rows = _grid.SelectedItems.Cast<AssetRow>().Where(r => r.TypeName == "Texture2D").ToList();
        if (rows.Count == 0)
        {
            _status.Text = "select one or more Texture2D objects to export as png";
            return;
        }
        var dialog = new OpenFolderDialog { Title = "Choose a folder for the png files" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        string folder = dialog.FolderName;
        _status.Text = $"exporting {rows.Count:N0} texture(s) as png...";
        var result = await Task.Run(() => TextureExporter.ExportAll(rows, folder, _catalog.Streams));
        _status.Text = result.IsOk ? $"exported {result.Value:N0} texture(s) as png" : result.Error!;
    }
}
