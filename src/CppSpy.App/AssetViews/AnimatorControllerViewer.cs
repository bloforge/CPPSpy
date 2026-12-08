using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class AnimatorControllerViewer : IAssetViewer
{
    private const int MaxStates = 500;

    public bool CanShow(AssetRow row) => row.TypeName == "AnimatorController";

    public async Task<Result<FrameworkElement>> CreateAsync(AssetViewContext context)
    {
        var read = await Task.Run(() => AnimatorControllerReader.Read(context.Row.Serialized, context.Row.Object));
        return read.IsOk
            ? Result<FrameworkElement>.Ok(Box(Describe(read.Value!)))
            : Result<FrameworkElement>.Fail(read.Error!);
    }

    private static string Describe(AnimatorControllerReader.Info controller)
    {
        var lines = new List<string>
        {
            $"name: {controller.Name}",
            $"clips: {controller.ClipCount:N0}",
            "",
            $"parameters: {controller.Parameters.Count:N0}",
        };
        lines.AddRange(controller.Parameters.Select(parameter => $"  {Name(parameter.Name)}  {parameter.Type}"));
        lines.Add("");
        lines.Add($"layers: {controller.Layers.Count:N0}");
        lines.AddRange(controller.Layers.Select(layer =>
            $"  {Name(layer.Name)}  weight {layer.DefaultWeight.ToString("0.###", CultureInfo.InvariantCulture)}, state machine {layer.StateMachine}"));
        int index = 0;
        foreach (var machine in controller.StateMachines)
        {
            lines.Add("");
            lines.Add($"state machine {index++}: {machine.States.Count:N0} states, default {Name(machine.DefaultState)}");
            int shown = 0;
            foreach (var state in machine.States)
            {
                if (shown++ == MaxStates) break;
                string speed = state.Speed.ToString("0.###", CultureInfo.InvariantCulture);
                lines.Add($"  {Name(state.Name)}  speed {speed}{(state.Loop ? ", loop" : string.Empty)}" +
                    (state.BlendTrees > 0 ? $", {state.BlendTrees} blend tree" : string.Empty));
                lines.AddRange(state.Transitions.Select(transition => $"      -> {Name(transition)}"));
            }
            if (machine.States.Count > MaxStates) lines.Add($"  ... {machine.States.Count - MaxStates:N0} more");
            if (machine.AnyStateTransitions.Count > 0)
            {
                lines.Add("  any state");
                lines.AddRange(machine.AnyStateTransitions.Select(transition => $"      -> {Name(transition)}"));
            }
        }
        return string.Join('\n', lines);
    }

    private static string Name(string text) => text.Length == 0 ? "(unnamed)" : text;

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
