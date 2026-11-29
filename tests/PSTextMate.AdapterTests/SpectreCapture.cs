using System.Globalization;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace PSTextMate.AdapterTests;

/// <summary>Renders a Spectre renderable to a string, as a console of the given width would show it.</summary>
internal static class SpectreCapture {
    internal static string RenderToString(object value, bool escapeAnsi = false, int? width = null) {
        ArgumentNullException.ThrowIfNull(value);
        if (value is not IRenderable renderable)
            throw new ArgumentException("Expected a native Spectre renderable.", nameof(value));
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        IAnsiConsole console = AnsiConsole.Create(new AnsiConsoleSettings {
            Out = new AnsiConsoleOutput(writer),
            Ansi = escapeAnsi ? AnsiSupport.No : AnsiSupport.Yes,
            ColorSystem = ColorSystemSupport.TrueColor,
            Interactive = InteractionSupport.No
        });
        // CI detection can override the requested ANSI setting during console creation.
        // Captures must honor the caller's format regardless of the host environment.
        console.Profile.Capabilities.Ansi = !escapeAnsi;
        console.Profile.Capabilities.Links = !escapeAnsi;
        if (width is > 0)
            console.Profile.Width = width.Value;
        console.Write(renderable);
        return writer.ToString();
    }
}
