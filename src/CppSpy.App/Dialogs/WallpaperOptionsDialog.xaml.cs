using System.Windows;

namespace CppSpy.App.Dialogs;

public partial class WallpaperOptionsDialog : Window
{
    private WallpaperOptionsDialog(bool blur, int intensity)
    {
        InitializeComponent();
        BlurBox.IsChecked = blur;
        IntensitySlider.Value = intensity;
        IntensityText.Text = $"{intensity}%";
        IntensitySlider.ValueChanged += (_, _) => IntensityText.Text = $"{(int)IntensitySlider.Value}%";
    }

    private bool Blur => BlurBox.IsChecked == true;
    private int Intensity => (int)IntensitySlider.Value;

    public static (bool Blur, int Intensity)? Ask(Window owner, bool blur, int intensity)
    {
        var dialog = new WallpaperOptionsDialog(blur, intensity) { Owner = owner };
        return dialog.ShowDialog() == true ? (dialog.Blur, dialog.Intensity) : null;
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
