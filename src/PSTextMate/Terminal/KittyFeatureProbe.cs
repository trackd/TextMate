namespace PSTextMate.Terminal;

internal readonly record struct KittyCapabilities(bool? Transmission, KittyFeatures Supported, KittyFeatures Known) {
    internal bool AnimationControl { get; init; }
    internal bool FrameData { get; init; }
    internal CapabilitySupport GetSupport(KittyFeatures feature) {
        if ((Known & feature & ~Supported) != 0) {
            return CapabilitySupport.Unsupported;
        }
        if (feature != KittyFeatures.None && (Supported & feature) == feature) {
            return CapabilitySupport.Supported;
        }
        return CapabilitySupport.Unknown;
    }

    internal KittyCapabilities WithVersion(ReadOnlySpan<char> identity) {
        if (!identity.StartsWith("kitty(", StringComparison.OrdinalIgnoreCase) && !identity.StartsWith("kitty ", StringComparison.OrdinalIgnoreCase)) {
            return this;
        }
        ReadOnlySpan<char> version = identity[5..].TrimStart("( ");
        int end = 0;
        while (end < version.Length && (char.IsAsciiDigit(version[end]) || version[end] == '.')) {
            end++;
        }
        if (!Version.TryParse(version[..end], out var parsed)) {
            return this;
        }
        var supported = FeaturesForVersion(parsed);
        return this with { Supported = Supported | (supported & ~Known), Known = Known | KittyFeatures.All };
    }

    private static KittyFeatures FeaturesForVersion(Version version) {
        var supported = KittyFeatures.SourceRectangle | KittyFeatures.Png | KittyFeatures.Deflate;
        if (version.Major > 0 || version.Minor >= 20) {
            supported |= KittyFeatures.CursorMovementPolicy | KittyFeatures.Animation;
        }
        if (version.Major > 0 || version.Minor >= 22) {
            supported |= KittyFeatures.FrameComposition;
        }
        if (version.Major > 0 || version.Minor >= 28) {
            supported |= KittyFeatures.UnicodePlaceholders;
        }
        if (version.Major > 0 || version.Minor >= 31) {
            supported |= KittyFeatures.RelativePlacements;
        }
        return supported;
    }
}

internal static class KittyFeatureProbe {
    // a=q confirms transmission; e= queries independently confirm optional features.
    // Older Kitty versions predate e= and use the identity fallback above.
    internal const string Query = "\x1b_Gi=31,s=1,v=1,a=q,t=d,f=24;AAAA\x1b\\"
        + "\x1b_Ga=q,i=32,e=p,x=1,y=1,w=1,h=1,C=1,U=1\x1b\\"
        + "\x1b_Ga=q,i=33,e=p,P=1,Q=1,H=1,V=1\x1b\\"
        + "\x1b_Ga=q,i=34,e=T,f=100,t=d,o=z,s=1,v=1,U=1\x1b\\"
        + "\x1b_Ga=q,i=35,e=a\x1b\\"
        + "\x1b_Ga=q,i=36,e=f\x1b\\"
        + "\x1b_Ga=q,i=37,e=c\x1b\\"
        + "\x1b[>q";

    // TerminalQuery splits at ESC; this segment contains _G controls and the reply payload.
    internal static void Read(ReadOnlySpan<char> segment, ref KittyCapabilities capabilities) {
        var body = segment[2..];
        int separator = body.IndexOf(';');
        if (separator <= 0) {
            return;
        }
        var controls = body[..separator];
        if (!HasUniqueControls(controls) || !uint.TryParse(Value(controls, 'i'), NumberStyles.None, CultureInfo.InvariantCulture, out uint id)) {
            return;
        }
        bool ok = body[(separator + 1)..].SequenceEqual("OK");
        if (id == 31) {
            capabilities = capabilities with { Transmission = ok };
        }
        else if (ok) {
            // A failed extension query does not prove which field was rejected.
            ReadFeatures(id, controls, ref capabilities);
        }
    }

    private static bool HasUniqueControls(ReadOnlySpan<char> controls) {
        ulong seen = 0;
        foreach (var range in controls.Split(',')) {
            var entry = controls[range];
            if (entry.Length < 3 || entry[1] != '=' || !char.IsAsciiLetter(entry[0])) {
                return false;
            }
            ulong bit = 1UL << (entry[0] - 'A');
            if ((seen & bit) != 0) {
                return false;
            }
            seen |= bit;
        }
        return true;
    }

    private static void ReadFeatures(uint id, ReadOnlySpan<char> controls, ref KittyCapabilities capabilities) {
        var action = Value(controls, 'e');
        switch (id) {
            case 32 when action.SequenceEqual("p"):
                ReadPlacement(controls, ref capabilities);
                break;
            case 33 when action.SequenceEqual("p"):
                ReadRelativePlacement(controls, ref capabilities);
                break;
            case 34 when action.SequenceEqual("T"):
                ReadTransmission(controls, ref capabilities);
                break;
            case 35 when action.SequenceEqual("a"):
                capabilities = capabilities with { AnimationControl = true };
                break;
            case 36 when action.SequenceEqual("f"):
                capabilities = capabilities with { FrameData = true };
                break;
            case 37 when action.SequenceEqual("c"):
                Assess(ref capabilities, KittyFeatures.FrameComposition, true);
                break;
        }
        if (capabilities.AnimationControl && capabilities.FrameData) {
            Assess(ref capabilities, KittyFeatures.Animation, true);
        }
    }

    private static void ReadPlacement(ReadOnlySpan<char> controls, ref KittyCapabilities capabilities) {
        ReadPlaceholders(controls, ref capabilities);
        Assess(ref capabilities, KittyFeatures.CursorMovementPolicy, Value(controls, 'C').SequenceEqual("1"));
        Assess(ref capabilities, KittyFeatures.SourceRectangle,
            Value(controls, 'x').SequenceEqual("1") && Value(controls, 'y').SequenceEqual("1")
            && Value(controls, 'w').SequenceEqual("1") && Value(controls, 'h').SequenceEqual("1"));
    }

    private static void ReadTransmission(ReadOnlySpan<char> controls, ref KittyCapabilities capabilities) {
        ReadPlaceholders(controls, ref capabilities);
        Assess(ref capabilities, KittyFeatures.Png, Value(controls, 'f').SequenceEqual("100"));
        Assess(ref capabilities, KittyFeatures.Deflate, Value(controls, 'o').SequenceEqual("z"));
    }

    private static void ReadRelativePlacement(ReadOnlySpan<char> controls, ref KittyCapabilities capabilities) {
        Assess(ref capabilities, KittyFeatures.RelativePlacements,
            Value(controls, 'P').SequenceEqual("1") && Value(controls, 'Q').SequenceEqual("1")
            && Value(controls, 'H').SequenceEqual("1") && Value(controls, 'V').SequenceEqual("1"));
    }

    private static void ReadPlaceholders(ReadOnlySpan<char> controls, ref KittyCapabilities capabilities) {
        // Either placement or transmission can positively confirm placeholders.
        bool supported = Value(controls, 'U').SequenceEqual("1");
        if (supported || capabilities.GetSupport(KittyFeatures.UnicodePlaceholders) != CapabilitySupport.Supported) {
            Assess(ref capabilities, KittyFeatures.UnicodePlaceholders, supported);
        }
    }

    private static void Assess(ref KittyCapabilities capabilities, KittyFeatures feature, bool supported) {
        capabilities = capabilities with {
            Known = capabilities.Known | feature,
            Supported = supported ? capabilities.Supported | feature : capabilities.Supported & ~feature
        };
    }

    private static ReadOnlySpan<char> Value(ReadOnlySpan<char> controls, char key) {
        foreach (var range in controls.Split(',')) {
            var entry = controls[range];
            if (entry[0] == key) {
                return entry[2..];
            }
        }
        return [];
    }
}
