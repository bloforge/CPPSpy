using System.Windows;
using System.Windows.Controls;
using CppSpy.App.Documents;

namespace CppSpy.App.AssetViews;

public sealed class PictureExportDialog : Window
{
    private readonly ComboBox _format = new() { Width = 120 };
    private readonly CheckBox _all = new() { Content = "every mip level and face or layer", Margin = new Thickness(0, 10, 0, 0) };

    public PictureExportDialog(Window owner, int count)
    {
        Title = "Save pictures";
        Owner = owner;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = $"{count} picture{(count == 1 ? string.Empty : "s")} selected" });
        var format = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        format.Children.Add(new TextBlock { Text = "format", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        foreach (var name in new[] { "png", "jpg", "tga" }) _format.Items.Add(name);
        _format.SelectedIndex = 0;
        format.Children.Add(_format);
        panel.Children.Add(format);
        panel.Children.Add(_all);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var save = new Button { Content = "choose folder", Width = 110, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = "cancel", Width = 80, IsCancel = true };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;
    }

    public PictureFileFormat Format => (PictureFileFormat)Math.Max(0, _format.SelectedIndex);

    public bool AllLevels => _all.IsChecked == true;
}
