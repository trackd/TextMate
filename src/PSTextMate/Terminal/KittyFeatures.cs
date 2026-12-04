namespace PSTextMate.Terminal;

/// <summary>Extensions assessed independently of basic Kitty image transmission.</summary>
[Flags]
public enum KittyFeatures {
    None = 0, UnicodePlaceholders = 1, CursorMovementPolicy = 2, SourceRectangle = 4,
    RelativePlacements = 8, Png = 16, Deflate = 32, Animation = 64, FrameComposition = 128,
    All = UnicodePlaceholders | CursorMovementPolicy | SourceRectangle | RelativePlacements
        | Png | Deflate | Animation | FrameComposition
}

public enum CapabilitySupport { Unknown, Supported, Unsupported }
