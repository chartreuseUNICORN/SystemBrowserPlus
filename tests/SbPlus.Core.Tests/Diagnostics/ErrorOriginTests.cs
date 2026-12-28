using System.Reflection;
using SbPlus.Core.Diagnostics;
using Xunit;

namespace SbPlus.Core.Tests.Diagnostics;

public class ErrorOriginTests
{
    private static readonly Assembly Ours = typeof(ErrorOriginTests).Assembly;
    private static readonly Assembly Other = typeof(ErrorOrigin).Assembly;

    [Fact]
    public void AnErrorBelongsToTheCodeItPassedThrough()
    {
        var error = Caught(() => int.Parse("x"));

        Assert.True(ErrorOrigin.IsIn(error, [Ours]));
        Assert.False(ErrorOrigin.IsIn(error, [Other]));
    }

    [Fact]
    public void AnErrorInsideAnotherCounts()
    {
        var wrapped = new InvalidOperationException("outer", Caught(() => int.Parse("x")));

        Assert.True(ErrorOrigin.IsIn(wrapped, [Ours]));
    }

    [Fact]
    public async Task AnErrorAfterAnAwaitCounts()
    {
        var error = await Assert.ThrowsAsync<FormatException>(async () =>
        {
            await Task.Yield();
            int.Parse("x");
        });

        Assert.True(ErrorOrigin.IsIn(error, [Ours]));
    }

    [Fact]
    public void AnErrorThatWasNeverThrownBelongsToNobody() =>
        Assert.False(ErrorOrigin.IsIn(new InvalidOperationException(), [Ours, Other]));

    private static Exception Caught(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            return ex;
        }

        throw new InvalidOperationException("Expected an error.");
    }
}
