using System.Windows;
using System.Windows.Controls;
using CppSpy.App.Services;

namespace CppSpy.App.Views;

public partial class FirstRunNote : UserControl
{
    private readonly Button[] _stars;
    private int _rating;

    public FirstRunNote()
    {
        InitializeComponent();
        _stars = new[] { Star1, Star2, Star3, Star4, Star5 };
        foreach (var name in PremadeThemes.Welcome)
        {
            var button = new Button { Content = name, Margin = new Thickness(0, 0, 6, 6) };
            button.Click += (_, _) => ThemePicked?.Invoke(name);
            ThemeList.Children.Add(button);
        }
    }

    public event Action<string>? ThemePicked;
    public event Action? PictureRequested;
    public event Action? StarRequested;
    public event Action<int>? Saved;
    public event Action? Skipped;

    private void OnPicture(object sender, RoutedEventArgs e) => PictureRequested?.Invoke();

    private void OnRate(object sender, RoutedEventArgs e)
    {
        _rating = int.Parse((string)((Button)sender).Tag);
        for (int i = 0; i < _stars.Length; i++)
            _stars[i].Content = i < _rating ? "★" : "☆";
    }

    private void OnStarRepo(object sender, RoutedEventArgs e) => StarRequested?.Invoke();

    private void OnSkip(object sender, RoutedEventArgs e) => Skipped?.Invoke();

    private void OnSave(object sender, RoutedEventArgs e) => Saved?.Invoke(_rating);
}
