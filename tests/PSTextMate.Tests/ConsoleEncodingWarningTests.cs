using System.Text;
using Xunit;

namespace PSTextMate.Tests;

public sealed class ConsoleEncodingWarningTests {
    [Fact]
    public void Warning_OnlyOccursForANewNonUtf8Encoding() {
        var state = new ConsoleEncodingWarning();
        Assert.False(state.ShouldWarn(65001));
        Assert.True(state.ShouldWarn(437));
        Assert.False(state.ShouldWarn(437));
        Assert.True(state.ShouldWarn(1252));
        Assert.False(state.ShouldWarn(1252));
        Assert.False(state.ShouldWarn(65001));
        Assert.False(state.ShouldWarn(65001));
        Assert.True(state.ShouldWarn(437));
    }

    [Fact]
    public void ConcurrentWarnings_AreEmittedOnceAndIndependentStatesDoNotSuppressEachOther() {
        var state = new ConsoleEncodingWarning();
        int warnings = 0;
        Parallel.For(0, 100, _ => {
            if (state.ShouldWarn(437))
                Interlocked.Increment(ref warnings);
        });
        Assert.Equal(1, warnings);
        Assert.True(new ConsoleEncodingWarning().ShouldWarn(437));
    }

    [Fact]
    public void Warning_ExplainsDegradationAndProvidesTheSessionFixWithoutChangingEncoding() {
        Encoding original = Console.OutputEncoding;
        string message = ConsoleEncodingWarning.Message(Encoding.ASCII);
        Assert.Contains("us-ascii", message);
        Assert.Contains("20127", message);
        Assert.Contains("Unicode characters, icons, and borders may be degraded", message);
        Assert.Contains("[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)", message);
        Assert.Same(original, Console.OutputEncoding);
    }
}
