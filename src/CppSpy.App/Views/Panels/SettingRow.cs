using System.Windows;
using System.Windows.Controls;

namespace CppSpy.App.Views.Panels;

public sealed class SettingRow : ContentControl
{
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(nameof(Label), typeof(string), typeof(SettingRow), new PropertyMetadata(""));
    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(nameof(Description), typeof(string), typeof(SettingRow), new PropertyMetadata(""));
    public static readonly DependencyProperty IsWideProperty = DependencyProperty.Register(nameof(IsWide), typeof(bool), typeof(SettingRow), new PropertyMetadata(false));

    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }

    public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }

    public bool IsWide { get => (bool)GetValue(IsWideProperty); set => SetValue(IsWideProperty, value); }

    public bool Matches(string query) =>
        Label.Contains(query, StringComparison.OrdinalIgnoreCase) || Description.Contains(query, StringComparison.OrdinalIgnoreCase);
}
