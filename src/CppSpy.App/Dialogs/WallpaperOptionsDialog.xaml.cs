using System.Windows;

namespace CppSpy.App.Dialogs;

public partial class WallpaperOptionsDialog : Window
{
    public readonly record struct Look(bool Blur, int Intensity, int Dim, int Panel);

    private readonly Action<Look> _preview;

    private WallpaperOptionsDialog(Look look, Action<Look> preview)
    {
        InitializeComponent();
        _preview = preview;
        BlurBox.IsChecked = look.Blur;
        IntensitySlider.Value = look.Intensity;
        DimSlider.Value = look.Dim;
        PanelSlider.Value = look.Panel;
        IntensitySlider.ValueChanged += (_, _) => Changed();
        DimSlider.ValueChanged += (_, _) => Changed();
        PanelSlider.ValueChanged += (_, _) => Changed();
        BlurBox.Click += (_, _) => _preview(Current);
        IntensityText.Text = $"{look.Intensity}%";
        DimText.Text = $"{look.Dim}%";
        PanelText.Text = $"{look.Panel}%";
    }

    private Look Current => new(BlurBox.IsChecked == true, (int)IntensitySlider.Value, (int)DimSlider.Value, (int)PanelSlider.Value);

    public static Look? Ask(Window owner, Look look, Action<Look> preview)
    {
        var dialog = new WallpaperOptionsDialog(look, preview) { Owner = owner };
        if (dialog.ShowDialog() == true) return dialog.Current;
        preview(look);
        return null;
    }

    private void Changed()
    {
        IntensityText.Text = $"{(int)IntensitySlider.Value}%";
        DimText.Text = $"{(int)DimSlider.Value}%";
        PanelText.Text = $"{(int)PanelSlider.Value}%";
        _preview(Current);
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
