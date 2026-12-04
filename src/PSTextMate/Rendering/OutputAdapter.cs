namespace PSTextMate.Rendering;

/// <summary>
/// An optional native output: TextMate's adapter assembly, the UI framework it renders with, and the PowerShell
/// module that supplies that framework. The core never references the framework's types.
/// </summary>
internal sealed record OutputAdapter(OutputFormat Format, string Backend, string Framework, string Module) {
    internal static readonly OutputAdapter Spectre = new(OutputFormat.Spectre, "Spectre", "Spectre.Console", "PwshSpectreConsole");
    internal static readonly OutputAdapter Fullscreen = new(OutputFormat.Fullscreen, "XenoAtom", "XenoAtom.Terminal.UI", "fullscreen");

    internal static OutputAdapter? For(OutputFormat format) => format switch {
        OutputFormat.Spectre => Spectre,
        OutputFormat.Fullscreen => Fullscreen,
        _ => null
    };

    /// <summary>TextMate's adapter, for example PSTextMate.Spectre.</summary>
    internal string Adapter { get; } = "PSTextMate." + Backend;

    /// <summary>The adapter's entry type, for example PSTextMate.Spectre.SpectreRenderer.</summary>
    internal string RendererType { get; } = "PSTextMate." + Backend + "." + Backend + "Renderer";

    /// <summary>The framework's assemblies share its first name: Spectre.Console.*, XenoAtom.*.</summary>
    internal string FrameworkPrefix { get; } = Framework[..(Framework.IndexOf('.') + 1)];
}
