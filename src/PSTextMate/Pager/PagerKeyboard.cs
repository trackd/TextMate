using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PSTextMate.Pager;

/// <summary>Terminal input independent of standard input, including when it belongs to a pipeline.</summary>
internal abstract class PagerKeyboard : IDisposable {
    internal abstract bool UsesVt { get; }
    internal abstract bool HasInput { get; }
    internal abstract char? ReadCharacter();

    // The query must read raw replies before the pager starts interpreting navigation keys.
    internal static PagerKeyboard OpenQuery() => OperatingSystem.IsWindows()
        ? new WindowsKeyboard(captureControlC: false, vt: true)
        : new UnixKeyboard(captureControlC: false);

    internal static bool IsAvailable() {
        if (OperatingSystem.IsWindows()) {
            using SafeFileHandle input = WindowsKeyboard.OpenInput();
            return !input.IsInvalid && new WindowsConsoleModeApi().Get(input.DangerousGetHandle(), out _);
        }
        return UnixKeyboard.HasTerminal();
    }

    internal static PagerKeyboard? Open(bool captureControlC) {
        if (!OperatingSystem.IsWindows())
            return UnixKeyboard.HasTerminal() ? new UnixKeyboard(captureControlC) : null;
        // ConPTY drops CSI u in key-record mode. Use terminal identity if the probe was inconclusive.
        TerminalCapabilities capabilities = TerminalCapabilities.Current;
        bool vt = capabilities.KittyKeyboardSupport == CapabilitySupport.Supported
            || capabilities.KittyKeyboardSupport == CapabilitySupport.Unknown
            && capabilities.Terminal is "kitty" or "ghostty" or "wezterm" or "contour" or "windowsterminal";
        return Console.IsInputRedirected || vt ? new WindowsKeyboard(captureControlC, vt) : null;
    }

    internal abstract bool TryReadKey(out ConsoleKeyInfo key);
    public abstract void Dispose();
}

internal sealed partial class WindowsKeyboard : PagerKeyboard {
    private readonly SafeFileHandle _input;
    private readonly ConsoleModeLease _modes;
    private ConsoleKeyInfo _lastKey;
    private int _repeats;
    private readonly VtKeyboardDecoder? _decoder;
    internal override bool UsesVt => _decoder is not null;

    internal static SafeFileHandle OpenInput() => CreateFile("CONIN$", 0xc0000000, 3, 0, 3, 0, 0);

    internal WindowsKeyboard(bool captureControlC, bool vt) {
        _input = OpenInput();
        try {
            if (_input.IsInvalid)
                throw Failure();
            _decoder = vt ? new VtKeyboardDecoder() : null;
            _modes = new ConsoleModeLease(new WindowsConsoleModeApi(_input.DangerousGetHandle()),
                processControlC: !captureControlC, vtInput: vt);
        }
        catch {
            _input.Dispose();
            throw;
        }
    }

    internal override bool TryReadKey(out ConsoleKeyInfo key) {
        if (_decoder is not null)
            return _decoder.TryRead(ReadCharacter, out key);
        return TryReadRecord(out key);
    }

    internal override char? ReadCharacter() => TryReadRecord(out ConsoleKeyInfo key) ? key.KeyChar : null;

    internal override bool HasInput {
        get {
            if (_repeats > 0)
                return true;
            // A release or resize can be queued when the command starts. Leave real keys in the console.
            while (true) {
                uint result = WaitForSingleObject(_input, 0);
                if (result == 258)
                    return false;
                if (result != 0 || PeekConsoleInput(_input, out InputRecord record, 1, out uint count) == 0)
                    throw Failure();
                if (count == 0)
                    return false;
                if (record is { Type: 1, KeyDown: not 0, VirtualKey: not (16 or 17 or 18) })
                    return true;
                if (ReadConsoleInput(_input, out _, 1, out _) == 0)
                    throw Failure();
            }
        }
    }

    private bool TryReadRecord(out ConsoleKeyInfo key) {
        if (_repeats > 0) {
            _repeats--;
            key = _lastKey;
            return true;
        }
        key = default;
        if (!HasInput)
            return false;
        if (ReadConsoleInput(_input, out InputRecord record, 1, out uint read) == 0)
            throw Failure();
        if (read == 0)
            return false;
        _repeats = Math.Max(0, record.RepeatCount - 1);
        key = _lastKey = new ConsoleKeyInfo((char)record.Character, (ConsoleKey)record.VirtualKey,
            (record.Modifiers & 0x10) != 0, (record.Modifiers & 3) != 0, (record.Modifiers & 12) != 0);
        return true;
    }

    public override void Dispose() {
        try {
            _modes.Dispose();
        }
        finally {
            _input.Dispose();
        }
    }

    private static IOException Failure() => new("Unable to read the console keyboard.", new Win32Exception(Marshal.GetLastPInvokeError()));

    [StructLayout(LayoutKind.Explicit, Size = 20)]
    private struct InputRecord {
        [FieldOffset(0)] internal ushort Type;
        [FieldOffset(4)] internal int KeyDown;
        [FieldOffset(8)] internal ushort RepeatCount;
        [FieldOffset(10)] internal ushort VirtualKey;
        [FieldOffset(14)] internal ushort Character;
        [FieldOffset(16)] internal uint Modifiers;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint WaitForSingleObject(SafeFileHandle handle, uint timeout);

    [LibraryImport("kernel32.dll", EntryPoint = "PeekConsoleInputW", SetLastError = true)]
    private static partial int PeekConsoleInput(SafeFileHandle handle, out InputRecord record, uint count, out uint read);

    [LibraryImport("kernel32.dll", EntryPoint = "ReadConsoleInputW", SetLastError = true)]
    private static partial int ReadConsoleInput(SafeFileHandle handle, out InputRecord record, uint count, out uint read);
}
