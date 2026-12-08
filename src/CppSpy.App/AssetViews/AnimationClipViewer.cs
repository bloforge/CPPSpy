using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class AnimationClipViewer : IAssetViewer
{
    private const int MaxPaths = 200;
    private const int MaxEvents = 200;

    public bool CanShow(AssetRow row) => row.TypeName == "AnimationClip";

    public async Task<Result<FrameworkElement>> CreateAsync(AssetViewContext context)
    {
        var read = await Task.Run(() => AnimationClipReader.Read(context.Row.Serialized, context.Row.Object));
        return read.IsOk
            ? Result<FrameworkElement>.Ok(Box(Describe(read.Value!)))
            : Result<FrameworkElement>.Fail(read.Error!);
    }

    private static string Describe(AnimationClipReader.Info clip)
    {
        var lines = new List<string>
        {
            $"name: {clip.Name}",
            $"length: {clip.Length.ToString("0.###", CultureInfo.InvariantCulture)} seconds",
            $"sample rate: {clip.SampleRate.ToString("0.###", CultureInfo.InvariantCulture)}",
            $"loop: {(clip.LoopTime || clip.WrapMode == 2 ? "yes" : "no")} (wrap mode {clip.WrapMode})",
            $"legacy: {(clip.Legacy ? "yes" : "no")}, compressed: {(clip.Compressed ? "yes" : "no")}",
            $"curves: rotation {clip.RotationCurves}, compressed rotation {clip.CompressedRotationCurves}, euler {clip.EulerCurves}, " +
                $"position {clip.PositionCurves}, scale {clip.ScaleCurves}, float {clip.FloatCurves}, object {clip.PPtrCurves}",
            $"bound paths: {clip.Paths.Count:N0}",
        };
        lines.AddRange(clip.Paths.Take(MaxPaths).Select(path => "  " + (path.Length == 0 ? "(root)" : path)));
        if (clip.Paths.Count > MaxPaths) lines.Add($"  ... {clip.Paths.Count - MaxPaths:N0} more");
        lines.Add($"events: {clip.Events.Count:N0}");
        foreach (var animationEvent in clip.Events.Take(MaxEvents))
        {
            string time = animationEvent.Time.ToString("0.###", CultureInfo.InvariantCulture);
            string function = animationEvent.FunctionName.Length == 0 ? "(no function)" : animationEvent.FunctionName;
            string data = animationEvent.Data.Length == 0 ? string.Empty : $", data \"{animationEvent.Data}\"";
            lines.Add($"  {time} s  {function}  int {animationEvent.IntParameter}, float {animationEvent.FloatParameter.ToString("0.###", CultureInfo.InvariantCulture)}{data}");
        }
        if (clip.Events.Count > MaxEvents) lines.Add($"  ... {clip.Events.Count - MaxEvents:N0} more");
        return string.Join('\n', lines);
    }

    private static TextBox Box(string text) => new()
    {
        Text = text,
        IsReadOnly = true,
        TextWrapping = TextWrapping.NoWrap,
        FontFamily = new FontFamily("Consolas"),
        Background = Brushes.Transparent,
        BorderThickness = new Thickness(0),
        Margin = new Thickness(8),
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
    };
}
