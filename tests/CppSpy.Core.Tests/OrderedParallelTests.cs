namespace CppSpy.Core.Tests;

public class OrderedParallelTests
{
    [Fact]
    public void ResultsArriveInOrder()
    {
        var results = new List<(int Index, int Value)>();

        OrderedParallel.Run(1000, () => 2, (factor, i) => i * factor, (i, value) => results.Add((i, value)));

        Assert.Equal(Enumerable.Range(0, 1000).Select(i => (i, i * 2)), results);
    }

    [Fact]
    public void TheFirstFailureKeepsItsType()
    {
        Assert.Throws<IOException>(() => OrderedParallel.Run<int, int>(10, () => 0, (_, _) => throw new IOException(), (_, _) => { }));
    }

    [Fact]
    public void CancellationStopsTheRun()
    {
        Assert.Throws<OperationCanceledException>(() => OrderedParallel.Run(10, () => 0, (_, i) => i, (_, _) => { }, new CancellationToken(true)));
    }
}
