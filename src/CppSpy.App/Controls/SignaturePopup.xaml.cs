using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using CppSpy.App.Services;
using CppSpy.Core.Scripting.Completion;

namespace CppSpy.App.Controls;

public partial class SignaturePopup : Popup
{
    private const int MaxLines = 6;

    public SignaturePopup() => InitializeComponent();

    public void Show(SignatureList list, Rect place)
    {
        PlacementRectangle = place;
        Lines.Children.Clear();
        foreach (string signature in list.Signatures.Take(MaxLines)) Lines.Children.Add(Line(signature, list.Argument));
        if (list.Signatures.Count > MaxLines) Lines.Children.Add(Text($"{list.Signatures.Count - MaxLines} more"));
        IsOpen = true;
    }

    private TextBlock Line(string signature, int argument)
    {
        var parts = SignatureText.Split(signature, argument);
        var line = Text("");
        line.Inlines.Add(new Run(parts.Before));
        var current = new Run(parts.Current) { FontWeight = FontWeights.SemiBold };
        current.SetResourceReference(TextElement.ForegroundProperty, ThemePalette.AccentKey);
        line.Inlines.Add(current);
        line.Inlines.Add(new Run(parts.After));
        return line;
    }

    private TextBlock Text(string text) =>
        new() { Text = text, FontSize = 12, Margin = new Thickness(0, 1, 0, 1), TextWrapping = TextWrapping.Wrap, FontFamily = (FontFamily)FindResource("MonoFont") };
}
