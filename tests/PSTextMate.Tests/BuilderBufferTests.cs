using Xunit;

namespace PSTextMate.Tests;

public sealed class BuilderBufferTests {
    [Fact]
    public void ReusingScratch_PreservesEveryBuiltSnapshot() {
        var firstStyle = new TextStyle(0x123456, -1, TextDecoration.Bold, "https://example.com/first");
        var secondStyle = new TextStyle(0x654321, -1, TextDecoration.Italic, "https://example.com/second");
        HighlightedDocument original = SyntaxHighlighter.PlainText("source");
        HighlightedDocument first;
        HighlightedDocument second;
        using (var builder = new PresentedTextBuilder()) {
            for (int index = 0; index < 2048; index++)
                builder.Append("🦊x", index % 2 == 0 ? firstStyle : secondStyle);
            first = builder.Build(original);
            builder.Append("\nlast", secondStyle);
            second = builder.Build(original);
        }
        for (int pass = 0; pass < 3; pass++) {
            using var other = new PresentedTextBuilder();
            for (int index = 0; index < 4096; index++)
                other.Append("replace", index % 2 == 0 ? TextStyle.Plain : secondStyle);
            other.Build(original);
        }
        Assert.Equal(string.Concat(Enumerable.Repeat("🦊x", 2048)), first.Text);
        Assert.Equal(first.Text + "\nlast", second.Text);
        Assert.Equal(2048, first.Ranges.Length);
        Assert.Equal(2049, second.Ranges.Length);
        for (int index = 0; index < 2048; index++) {
            var expected = new StyledRange(index * 3, 3, index % 2 == 0 ? firstStyle : secondStyle);
            Assert.Equal(expected, first.Ranges.Span[index]);
            Assert.Equal(expected, second.Ranges.Span[index]);
        }
        Assert.Equal(new HighlightedLine(0, first.Text.Length, 0, 2048), first.Lines.Span[0]);
        Assert.Equal(new HighlightedLine(first.Text.Length + 1, 4, 2048, 1), second.Lines.Span[1]);
    }

    [Fact]
    public void NestedConcurrentAndFailedBuilders_KeepIndependentOwnership() {
        var results = new HighlightedDocument[32];
        Parallel.For(0, results.Length, index => {
            string text = $"owner {index} 🦊";
            HighlightedDocument original = SyntaxHighlighter.PlainText(text);
            using var outer = new PresentedTextBuilder();
            outer.Append(text, new TextStyle(index, -1, TextDecoration.Bold));
            using (var inner = new PresentedTextBuilder()) {
                inner.Append("nested", TextStyle.Plain);
                Assert.Equal("nested", inner.Build(original).Text);
            }
            Assert.Throws<ArgumentOutOfRangeException>(() => {
                using var failed = new PresentedTextBuilder();
                failed.Append("partial", TextStyle.Plain);
                failed.AppendSlice(original, -1, 1);
            });
            results[index] = outer.Build(original);
        });
        for (int index = 0; index < results.Length; index++) {
            Assert.Equal($"owner {index} 🦊", results[index].Text);
            Assert.Equal(index, Assert.Single(results[index].Ranges.ToArray()).Style.Foreground);
        }
    }

    [Fact]
    public void OversizedScratch_PreservesRangesAfterRepeatedDisposal() {
        const int count = 70000;
        var builder = new PresentedTextBuilder();
        HighlightedDocument result;
        var style = new TextStyle(0x123456, -1, TextDecoration.Bold);
        try {
            for (int index = 0; index < count; index++)
                builder.Append("x", index % 2 == 0 ? style : TextStyle.Plain);
            result = builder.Build(SyntaxHighlighter.PlainText(new string('x', count)));
        }
        finally {
            builder.Dispose();
            builder.Dispose();
        }
        Assert.Throws<ObjectDisposedException>(() => builder.Build(SyntaxHighlighter.PlainText("")));
        Assert.Throws<ObjectDisposedException>(() => builder.Append("disposed", style));
        Assert.Equal(new string('x', count), result.Text);
        Assert.Equal(count, result.Ranges.Length);
        for (int index = 0; index < count; index++)
            Assert.Equal(new StyledRange(index, 1, index % 2 == 0 ? style : TextStyle.Plain), result.Ranges.Span[index]);
    }
}
