using System.Windows;
using System.Windows.Controls;
using CppSpy.Core.Assets;

namespace CppSpy.App.Documents;

public sealed class SceneListDocument : UserControl, IDocumentView
{
    private readonly Func<string, bool> _hasLevel;
    private readonly Action<BuildScene> _open;
    private readonly ListBox _list = new();
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 4, 8, 4) };

    public SceneListDocument(string title, IReadOnlyList<BuildScene> scenes, Func<string, bool> hasLevel, Action<BuildScene> open)
    {
        _hasLevel = hasLevel;
        _open = open;
        Title = title;
        Key = $"scenes:{title}";
        var layout = new DockPanel();
        DockPanel.SetDock(_status, Dock.Top);
        layout.Children.Add(_status);
        layout.Children.Add(_list);
        Content = layout;
        foreach (var scene in scenes)
        {
            string note = hasLevel(scene.LevelFile) ? string.Empty : "  (not in the loaded files)";
            _list.Items.Add(new ListBoxItem { Content = $"{scene.Index}  {scene.Name}  {scene.Path}{note}", Tag = scene });
        }
        _status.Text = scenes.Count == 0 ? "no scenes in build settings" : $"{scenes.Count:N0} scene(s) in build settings, double-click to open the hierarchy";
        _list.MouseDoubleClick += (_, _) => OpenSelected();
        _list.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            OpenSelected();
            e.Handled = true;
        };
    }

    public string Key { get; }

    public string Title { get; }

    public void RefreshContent() { }

    private void OpenSelected()
    {
        if (_list.SelectedItem is not ListBoxItem { Tag: BuildScene scene }) return;
        if (!_hasLevel(scene.LevelFile))
        {
            _status.Text = $"{scene.LevelFile} is not in the loaded files";
            return;
        }
        _open(scene);
    }
}
