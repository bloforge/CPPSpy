using System.Windows;

namespace CppSpy.App.Dialogs;

public partial class WallpaperOptionsDialog : Window
{
    private readonly Action<bool, int> _preview;

    private WallpaperOptionsDialog(bool blur, int intensity, Action<bool, int> preview)
    {
        InitializeComponent();
        _preview = preview;
        BlurBox.IsChecked = blur;
        IntensitySlider.Value = intensity;
        IntensityText.Text = $"{intensity}%";
        IntensitySlider.ValueChanged += (_, _) =>
        {
            IntensityText.Text = $"{Intensity}%";
            _preview(Blur, Intensity);
        };
        BlurBox.Click += (_, _) => _preview(Blur, Intensity);
    }

    private bool Blur => BlurBox.IsChecked == true;
    private int Intensity => (int)IntensitySlider.Value;

    public static (bool Blur, int Intensity)? Ask(Window owner, bool blur, int intensity, Action<bool, int> preview)
    {
        var dialog = new WallpaperOptionsDialog(blur, intensity, preview) { Owner = owner };
        if (dialog.ShowDialog() == true) return (dialog.Blur, dialog.Intensity);
        preview(blur, intensity);
        return null;
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
