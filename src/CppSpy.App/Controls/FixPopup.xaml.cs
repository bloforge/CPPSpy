using System.Windows;
using System.Windows.Controls.Primitives;
using CppSpy.App.Documents;
using CppSpy.Core.Scripting.Fixes;

namespace CppSpy.App.Controls;

public partial class FixPopup : Popup
{
    public FixPopup() => InitializeComponent();

    public event Action<ScriptFix>? Picked;

    public void Show(ScriptProblem problem, Rect place)
    {
        PlacementRectangle = place;
        DataContext = problem;
        IsOpen = true;
    }

    private void OnFixClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ScriptFix fix }) Picked?.Invoke(fix);
    }
}
