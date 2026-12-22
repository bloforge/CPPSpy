using System.Windows;
using System.Windows.Controls;

namespace CppSpy.App.Views.Panels;

public sealed class SettingSection : ItemsControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(SettingSection), new PropertyMetadata(""));

    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    public int Filter(string query)
    {
        bool all = query.Length == 0 || Title.Contains(query, StringComparison.OrdinalIgnoreCase);
        int shown = 0;
        foreach (var row in Items.OfType<SettingRow>())
        {
            bool match = all || row.Matches(query);
            row.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
            if (match) shown++;
        }
        Visibility = shown > 0 ? Visibility.Visible : Visibility.Collapsed;
        return shown;
    }
}
