using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace CppSpy.App.Services;

public static class HoverMotion
{
    public const string None = "None", Fade = "Fade", Glow = "Glow", Lift = "Lift", Grow = "Grow";
    public const int MinSpeed = 60, MaxSpeed = 500;
    private const double LiftBy = -2, GrowTo = 1.04, PressTo = 0.96;

    public static readonly IReadOnlyList<string> Effects = new[] { None, Fade, Glow, Lift, Grow };

    private sealed record Moves(ScaleTransform Scale, TranslateTransform Shift);

    private static readonly DependencyProperty MovesProperty =
        DependencyProperty.RegisterAttached("Moves", typeof(Moves), typeof(HoverMotion), new PropertyMetadata(null));

    public static void Initialize()
    {
        foreach (var type in new[] { typeof(ButtonBase), typeof(TabItem), typeof(ListBoxItem) })
        {
            EventManager.RegisterClassHandler(type, UIElement.MouseEnterEvent, new MouseEventHandler((sender, _) => Hover((Control)sender, true)));
            EventManager.RegisterClassHandler(type, UIElement.MouseLeaveEvent, new MouseEventHandler((sender, _) => Hover((Control)sender, false)));
        }
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((sender, _) => Press((Control)sender)), true);
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.LostMouseCaptureEvent, new MouseEventHandler((sender, _) => Move((Control)sender, ((Control)sender).IsMouseOver)), true);
    }

    public static void FadeIn(UIElement element)
    {
        if (!AppSettings.Shared.TabFade || !Allowed) return;
        var animation = Animation(1);
        animation.From = 0;
        animation.FillBehavior = FillBehavior.Stop;
        element.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    private static bool Allowed => SystemParameters.ClientAreaAnimation;

    private static string Effect => Allowed ? AppSettings.Shared.HoverEffect : None;

    private static void Hover(Control control, bool over)
    {
        if (Part(control, "Hover") is { } hover) Show(hover, over, Effect != None);
        if (Part(control, "Glow") is not { } glow) return;
        if (Effect == Glow || glow.HasAnimatedProperties) Show(glow, over && Effect == Glow, Effect != None);
        Move(control, over);
    }

    private static void Press(Control control)
    {
        if (!AppSettings.Shared.PressEffect || !Allowed || Part(control, "Glow") is null || MovesOf(control) is not { } moves) return;
        moves.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, Animation(PressTo));
        moves.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, Animation(PressTo));
    }

    private static void Move(Control control, bool over)
    {
        bool moving = over && Effect is Lift or Grow;
        if ((!moving && control.GetValue(MovesProperty) is null) || MovesOf(control) is not { } moves) return;
        double scale = over && Effect == Grow ? GrowTo : 1;
        moves.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, Animation(scale));
        moves.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, Animation(scale));
        moves.Shift.BeginAnimation(TranslateTransform.YProperty, Animation(over && Effect == Lift ? LiftBy : 0));
    }

    private static void Show(FrameworkElement part, bool shown, bool animate)
    {
        if (!animate)
        {
            part.BeginAnimation(UIElement.OpacityProperty, null);
            return;
        }
        var animation = Animation(shown ? 1 : 0);
        if (shown && !part.HasAnimatedProperties) animation.From = 0;
        part.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    private static Moves? MovesOf(Control control)
    {
        if (control.GetValue(MovesProperty) is Moves known) return known;
        if (control.Tag is "caption" || !control.RenderTransform.Value.IsIdentity) return null;
        var moves = new Moves(new ScaleTransform(), new TranslateTransform());
        control.RenderTransformOrigin = new Point(0.5, 0.5);
        control.RenderTransform = new TransformGroup { Children = { moves.Scale, moves.Shift } };
        control.SetValue(MovesProperty, moves);
        return moves;
    }

    private static FrameworkElement? Part(Control control, string name) => control.Template?.FindName(name, control) as FrameworkElement;

    private static DoubleAnimation Animation(double to) =>
        new(to, TimeSpan.FromMilliseconds(Math.Clamp(AppSettings.Shared.MotionSpeed, MinSpeed, MaxSpeed))) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
}
