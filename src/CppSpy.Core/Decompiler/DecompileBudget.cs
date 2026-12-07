using System.Diagnostics;

namespace CppSpy.Core.Decompiler;

internal static class DecompileBudget
{
    public static readonly TimeSpan PerMethod = TimeSpan.FromSeconds(10);

    [ThreadStatic] private static long _deadline;
    [ThreadStatic] private static int _calls;
    [ThreadStatic] private static CancellationToken _token;

    public static bool Expired => _deadline != 0 && Stopwatch.GetTimestamp() > _deadline;

    public static T Run<T>(TimeSpan limit, CancellationToken cancellationToken, Func<T> action)
    {
        var (deadline, token) = (_deadline, _token);
        _deadline = Stopwatch.GetTimestamp() + (long)(limit.TotalSeconds * Stopwatch.Frequency);
        _token = cancellationToken;
        try { return action(); }
        finally { (_deadline, _token) = (deadline, token); }
    }

    public static void Check()
    {
        if (_deadline != 0 && (++_calls & 63) == 0) CheckNow();
    }

    public static void CheckNow()
    {
        if (_deadline == 0) return;
        _token.ThrowIfCancellationRequested();
        if (Expired) throw new DecompileTimeoutException();
    }
}
