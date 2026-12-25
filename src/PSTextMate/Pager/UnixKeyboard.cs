using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PSTextMate.Pager;

/// <summary>Reads the controlling terminal independently of the pipe on Linux and macOS.</summary>
internal sealed partial class UnixKeyboard : PagerKeyboard {
    internal override bool UsesVt => true;
    private readonly VtKeyboardDecoder _keys = new();
    private readonly SafeFileHandle _input;
    private readonly TerminalAttributes _original;
    private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
    private readonly char[] _characters = new char[2];
    private bool _pending;
    private readonly byte[] _byte = new byte[1];

    private static SafeFileHandle OpenInput() => File.OpenHandle("/dev/tty", FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

    internal static bool HasTerminal() {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
            return false;
        try {
            using SafeFileHandle input = OpenInput();
            return IsForeground(input) && GetAttributes(input, out _) == 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
            return false;
        }
    }

    private static bool IsForeground(SafeFileHandle input) => GetForegroundGroup(input) == GetProcessGroup();

    internal UnixKeyboard(bool captureControlC) {
        _input = OpenInput();
        try {
            if (!IsForeground(_input) || GetAttributes(_input, out _original) != 0)
                throw new IOException("Unable to read terminal settings.");
            TerminalAttributes raw = _original;
            MakeRaw(ref raw);
            // Keep output processing and signal delivery for the streaming pipeline.
            if (OperatingSystem.IsMacOS()) {
                raw.MacOutput = _original.MacOutput;
                if (!captureControlC)
                    raw.MacLocal |= _original.MacLocal & 0x80;
            }
            else {
                raw.LinuxOutput = _original.LinuxOutput;
                if (!captureControlC)
                    raw.LinuxLocal |= _original.LinuxLocal & 1;
            }
            if (SetAttributes(_input, 0, in raw) != 0)
                throw new IOException("Unable to set terminal input mode.");
        }
        catch {
            _input.Dispose();
            throw;
        }
    }

    public override void Dispose() {
        try {
            if (SetAttributes(_input, 0, in _original) != 0)
                throw new IOException("Unable to restore terminal settings.");
        }
        finally {
            _input.Dispose();
        }
    }

    internal override bool TryReadKey(out ConsoleKeyInfo key) => _keys.TryRead(ReadCharacter, out key);

    internal override bool HasInput {
        get {
            var descriptor = new PollDescriptor { File = _input.DangerousGetHandle().ToInt32(), Events = 1 };
            int ready = Poll(ref descriptor, 1, 0);
            if (ready == 0 || ready < 0 && Marshal.GetLastPInvokeError() == 4)
                return false;
            if (ready < 0 || descriptor.Returned != 1)
                throw new IOException("Unable to poll the terminal keyboard.");
            return true;
        }
    }

    internal override char? ReadCharacter() {
        if (_pending) {
            _pending = false;
            return _characters[1];
        }
        if (!HasInput)
            return null;
        if (Read(_input, out _byte[0], 1) != 1)
            throw new IOException("Unable to read the terminal keyboard.");
        int decoded = _decoder.GetChars(_byte, _characters, flush: false);
        _pending = decoded == 2;
        return decoded == 0 ? null : _characters[0];
    }

    // libc owns the termios layout. Only the output and local flags differ between the supported ABIs.
    [StructLayout(LayoutKind.Explicit, Size = 128)]
    private struct TerminalAttributes {
        [FieldOffset(4)] internal uint LinuxOutput;
        [FieldOffset(12)] internal uint LinuxLocal;
        [FieldOffset(8)] internal ulong MacOutput;
        [FieldOffset(24)] internal ulong MacLocal;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PollDescriptor {
        internal int File;
        internal short Events;
        internal short Returned;
    }

    [LibraryImport("libc", EntryPoint = "tcgetattr")]
    private static partial int GetAttributes(SafeFileHandle input, out TerminalAttributes attributes);
    [LibraryImport("libc", EntryPoint = "tcsetattr")]
    private static partial int SetAttributes(SafeFileHandle input, int action, in TerminalAttributes attributes);
    [LibraryImport("libc", EntryPoint = "cfmakeraw")]
    private static partial void MakeRaw(ref TerminalAttributes attributes);
    [LibraryImport("libc", EntryPoint = "tcgetpgrp")]
    private static partial int GetForegroundGroup(SafeFileHandle input);
    [LibraryImport("libc", EntryPoint = "getpgrp")]
    private static partial int GetProcessGroup();
    [LibraryImport("libc", EntryPoint = "poll", SetLastError = true)]
    private static partial int Poll(ref PollDescriptor descriptor, nuint count, int timeout);
    [LibraryImport("libc", EntryPoint = "read", SetLastError = true)]
    private static partial nint Read(SafeFileHandle input, out byte value, nuint count);
}
