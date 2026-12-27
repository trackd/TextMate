using System.Text;
using Xunit;

namespace PSTextMate.Tests;

[Collection(nameof(TerminalCapabilitiesTests))]
public sealed class KittyFeatureTests {
    [Theory]
    [InlineData("\u001b_Gi=32,e=p,C=1,U=1,x=1,y=1,w=1,h=1;OK\u001b\\", true)]
    [InlineData("\u001b_Gi=32,U=0,e=p;OK\u001b\\", false)]
    public void FeatureReplies_AssessEchoedValuesSeparatelyFromBasicSupport(string reply, bool placeholders) {
        TerminalQuery.Result result = TerminalQuery.Parse("\u001b_Gi=31;OK\u001b\\" + reply + "\u001b[?62c");
        TerminalCapabilities capabilities = TerminalCapabilities.FromProbe(result, static _ => null);
        Assert.True(capabilities.Kitty);
        Assert.Equal(placeholders ? CapabilitySupport.Supported : CapabilitySupport.Unsupported,
            capabilities.GetKittySupport(KittyFeatures.UnicodePlaceholders));
        Assert.Equal(placeholders, capabilities.Graphics.KittyUnicodePlaceholders);
        Assert.Equal(CapabilitySupport.Unknown, capabilities.GetKittySupport(KittyFeatures.Animation));
    }

    [Theory]
    [InlineData("\u001b_Gi=31;OK\u001b\\")]
    [InlineData("\u001b_Gi=32,U=1;OK\u001b\\")]
    [InlineData("\u001b_Gi=32,e=T,U=1;OK\u001b\\")]
    [InlineData("\u001b_Gi=32,e=p,U=1;OKAY\u001b\\")]
    [InlineData("\u001b_Gi=32,e=p,U=1,U=0;OK\u001b\\")]
    [InlineData("\u001b_Gi=+32,e=p,U=1;OK\u001b\\")]
    [InlineData("\u001b_Gi= 32,e=p,U=1;OK\u001b\\")]
    [InlineData("\u001b_Gi=32 ,e=p,U=1;OK\u001b\\")]
    public void FeatureReplies_DoNotInferExtensionsFromIncompleteOrMismatchedEvidence(string reply) {
        TerminalCapabilities capabilities = TerminalCapabilities.FromProbe(TerminalQuery.Parse(reply), static _ => null);
        Assert.Equal(CapabilitySupport.Unknown, capabilities.GetKittySupport(KittyFeatures.UnicodePlaceholders));
        Assert.False(capabilities.Graphics.KittyUnicodePlaceholders);
    }

    [Theory]
    [InlineData("0.27.0", CapabilitySupport.Unsupported)]
    [InlineData("0.28.0", CapabilitySupport.Supported)]
    [InlineData("0.50.0", CapabilitySupport.Supported)]
    public void KittyVersions_ProvidePlaceholderFallbackAndFeatureRepliesOverrideIt(string version, CapabilitySupport expected) {
        string identity = $"\u001bP>|kitty({version})\u001b\\\u001b_Gi=31;OK\u001b\\";
        TerminalCapabilities capabilities = TerminalCapabilities.FromProbe(TerminalQuery.Parse(identity), static _ => null);
        Assert.Equal(expected, capabilities.GetKittySupport(KittyFeatures.UnicodePlaceholders));
        capabilities = TerminalCapabilities.FromProbe(TerminalQuery.Parse(identity + "\u001b_Gi=32,e=p;OK\u001b\\"), static _ => null);
        Assert.Equal(CapabilitySupport.Unsupported, capabilities.GetKittySupport(KittyFeatures.UnicodePlaceholders));
    }

    [Fact]
    public void FeatureReplies_MapRelativeCompressionPngAndAnimationWithoutDependingOnReplyOrder() {
        const string replies = "\u001b_Gi=34,e=T,U=1,o=z,f=100;OK\u001b\\\u001b_Gi=32,e=p;OK\u001b\\"
            + "\u001b_Gi=33,e=p,P=1,Q=1,H=1,V=1;OK\u001b\\\u001b_Gi=36,e=f;OK\u001b\\"
            + "\u001b_Gi=35,e=a;OK\u001b\\\u001b_Gi=37,e=c;OK\u001b\\";
        var result = TerminalQuery.Parse(replies);
        Assert.Equal(KittyFeatures.UnicodePlaceholders | KittyFeatures.RelativePlacements | KittyFeatures.Deflate
            | KittyFeatures.Png | KittyFeatures.Animation | KittyFeatures.FrameComposition, result.Features);
        Assert.True((result.KnownFeatures & KittyFeatures.SourceRectangle) != 0);
        Assert.True(TerminalQuery.Probe.EndsWith("\u001b[c", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("+31")]
    [InlineData(" 31")]
    [InlineData("31 ")]
    public void TransmissionReplies_RejectNonProtocolImageIds(string id) {
        TerminalQuery.Result result = TerminalQuery.Parse($"\u001b_Gi={id};OK\u001b\\");
        Assert.Null(result.Kitty);
        Assert.Equal(KittyFeatures.None, result.Features);
        Assert.Equal(KittyFeatures.None, result.KnownFeatures);
    }

    [Theory]
    [InlineData("\u001b_Gi=35,e=a;OK\u001b\\")]
    [InlineData("\u001b_Gi=36,e=f;OK\u001b\\")]
    [InlineData("\u001b_Gi=35,e=a;OK\u001b\\\u001b_Gi=36,e=f;ENOTSUP\u001b\\")]
    public void AnimationReplies_RequireBothControlAndFrameActions(string replies) {
        var partial = TerminalCapabilities.FromProbe(TerminalQuery.Parse(replies), static _ => null);
        Assert.Equal(CapabilitySupport.Unknown, partial.GetKittySupport(KittyFeatures.Animation));
        var complete = TerminalCapabilities.FromProbe(TerminalQuery.Parse(replies
            + "\u001b_Gi=36,e=f;OK\u001b\\\u001b_Gi=35,e=a;OK\u001b\\"), static _ => null);
        Assert.Equal(CapabilitySupport.Supported, complete.GetKittySupport(KittyFeatures.Animation));
    }

    [Fact]
    public void FeatureAssessment_ParsesSpansWithoutAllocating() {
        KittyCapabilities state = default;
        for (int index = 0; index < 100; index++) {
            KittyFeatureProbe.Read("_Gi=32,e=p,U=1,C=1,x=1,y=1,w=1,h=1;OK", ref state);
        }
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 100; index++) {
            KittyFeatureProbe.Read("_Gi=32,e=p,U=1,C=1,x=1,y=1,w=1,h=1;OK", ref state);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(0, allocated);
        Assert.Equal(CapabilitySupport.Supported,
            state.GetSupport(KittyFeatures.UnicodePlaceholders | KittyFeatures.CursorMovementPolicy | KittyFeatures.SourceRectangle));
    }

    [Fact]
    public void PlaceholderRows_EncodeCoordinatesFullImageIdsAndBackgroundWithoutAllocating() {
        using var writer = new TextBufferWriter();
        KittyPlaceholder.WriteRow(writer, 0x0200002a, 1, 2, 0x112233);
        string encoded = writer.ToString();
        Assert.Contains("38;2;0;0;42", encoded);
        Assert.Contains("48;2;17;34;51", encoded);
        Assert.Contains("\U0010eeee\u030d\u0305\u030e\U0010eeee\u030d\u030d\u030e", encoded);
        writer.Clear();
        for (int index = 0; index < 100; index++) { KittyPlaceholder.WriteRow(writer, 42, 0, 20); writer.Clear(); }
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 100; index++) { KittyPlaceholder.WriteRow(writer, 42, 0, 20); writer.Clear(); }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - start);
        Assert.Throws<ArgumentOutOfRangeException>(() => KittyPlaceholder.WriteRow(writer, 1, KittyPlaceholder.MaximumCells, 1));
    }

    [Theory]
    [InlineData(TerminalColorDepth.Standard)]
    [InlineData(TerminalColorDepth.EightBit)]
    public void PlaceholderIds_AreNeverQuantizedWithTextColors(TerminalColorDepth depth) {
        TerminalColorDepth previous = VT.ColorDepth;
        try {
            VT.ColorDepth = depth;
            using var writer = new TextBufferWriter();
            KittyPlaceholder.WriteRow(writer, 0xabcdef, 0, 1);
            Assert.Contains("38;2;171;205;239;59m", writer.ToString(), StringComparison.Ordinal);
        }
        finally {
            VT.ColorDepth = previous;
        }
    }

    [Fact]
    public void PlaceholderPager_UsesTheImageDocumentsBackgroundInStreamingHistory() {
        using var spool = new PagerSpool();
        HighlightedDocument image = VT.Parse("\u001b_Ga=T,f=100,c=2,r=1;AAAA\u001b\\");
        image = DocumentPresentation.Prepare(image, new RendererOptions { Background = true });
        spool.Append(image);
        var state = new PagerState(spool) { KeepImagesWhole = true, KittyUnicodePlaceholders = true };
        state.Resize(20, 4);
        using var frame = new PagerFrame();
        var terminal = new PlaceholderTerminal();
        frame.Draw(state, terminal);
        using var expected = new TextBufferWriter();
        KittyPlaceholder.WriteRow(expected, 1, 0, 2, image.DefaultStyle.Background);
        Assert.Contains(expected.ToString(), terminal.Output.ToString());
    }

    [Fact]
    public void PlaceholderPager_ClipsAndScrollsImagesWithoutRetransmittingAndDeletesOwnedUploads() {
        using var spool = new PagerSpool();
        spool.Append(VT.Parse("\u001b_Ga=T,f=100,c=2,r=4;AAAA\u001b\\"));
        for (int index = 0; index < 12; index++) spool.Append("after", TextStyle.Plain);
        spool.Complete();
        var state = new PagerState(spool) { KeepImagesWhole = true, KittyUnicodePlaceholders = true };
        state.Resize(20, 4);
        using var frame = new PagerFrame();
        var terminal = new PlaceholderTerminal();
        frame.Draw(state, terminal);
        Assert.Contains("U=1,c=2,r=4", terminal.Output.ToString());
        Assert.Contains("\U0010eeee\u0305\u0305", terminal.Output.ToString(), StringComparison.Ordinal);
        terminal.Output.Clear();
        state.Handle(new ConsoleKeyInfo('\0', ConsoleKey.DownArrow, false, false, false));
        Assert.Equal(1, state.Top);
        frame.Draw(state, terminal);
        string moved = terminal.Output.ToString();
        Assert.DoesNotContain("a=T", moved);
        Assert.DoesNotContain("a=d", moved);
        Assert.Contains("\U0010eeee\u030d\u0305", moved, StringComparison.Ordinal);
        terminal.Output.Clear();
        frame.ClearGraphics(terminal);
        Assert.Equal("\u001b_Ga=d,d=I,i=1,q=2;\u001b\\", terminal.Output.ToString());
        Assert.False(frame.HasKittyPlacements);
    }

    [Theory]
    [InlineData("", 1, 1)]
    [InlineData("c=2,", 2, 1)]
    [InlineData("r=2,", 4, 2)]
    public void PlaceholderPager_PreservesNativeAndAspectRatioSizing(string sizing, int columns, int rows) {
        using var spool = new PagerSpool();
        spool.Append(VT.Parse($"\u001b_Ga=T,f=32,s=1,v=1,{sizing}q=2;AAAAAA==\u001b\\"));
        for (int index = 0; index < 12; index++) spool.Append("after", TextStyle.Plain);
        spool.Complete();
        var state = new PagerState(spool) { KeepImagesWhole = true, KittyUnicodePlaceholders = true };
        state.Resize(20, 6);
        using var frame = new PagerFrame();
        var terminal = new PlaceholderTerminal();
        frame.Draw(state, terminal);
        string output = terminal.Output.ToString();
        Assert.Contains("a=T,f=32,s=1,v=1,", output);
        Assert.DoesNotContain("U=1", output);
        Assert.DoesNotContain("\U0010eeee", output);
        Assert.Equal(columns, spool.ReadImage(0).Width);
        Assert.Equal(rows, spool.ReadImage(0).Height);
        if (rows > 1) {
            state.Handle(new ConsoleKeyInfo('\0', ConsoleKey.DownArrow, false, false, false));
            Assert.Equal(rows, state.Top); // The direct path must keep whole-image navigation.
        }
    }

    private sealed class PlaceholderTerminal : IPagerTerminal {
        internal readonly StringBuilder Output = new();
        public TerminalGraphics Graphics => new(false, 10, 20, Kitty: true) { KittyUnicodePlaceholders = true };
        public int Width => 20;
        public int Height => 4;
        public void Begin() { }
        public void End() { }
        public void Flush() { }
        public void Idle() { }
        public void Write(ReadOnlySpan<char> text) => Output.Append(text);
        public bool TryReadKey(out ConsoleKeyInfo key) { key = default; return false; }
    }
}
