using System.Runtime.CompilerServices;

namespace PSTextMate.AdapterTests;

internal static class TestEnvironment {
    /// <summary>
    /// Parity assertions compare 24-bit ANSI output. Detection follows the environment, and CI runners on Linux
    /// and macOS set no COLORTERM, so pin the depth instead of inheriting the runner's.
    /// </summary>
    [ModuleInitializer]
    internal static void Initialize() => VT.ColorDepth = TerminalColorDepth.TrueColor;
}
