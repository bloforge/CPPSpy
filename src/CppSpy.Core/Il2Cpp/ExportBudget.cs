using System.Diagnostics;

namespace CppSpy.Core.Il2Cpp;

internal sealed class ExportBudget
{
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Least = TimeSpan.FromMilliseconds(1);

    private readonly Stopwatch _watch = Stopwatch.StartNew();

    public TimeSpan Remaining => Limit - _watch.Elapsed is var left && left > Least ? left : Least;
}
