using System;
using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

// Give the child its own console so the test never reads or changes the runner's terminal.
public static class PipedPagerConsole {
    // A test runner with redirected stdout can pass that pipe into the pseudoconsole.
    // Bind the isolated launcher's stdout to its own console before it starts the piped child.
    public static SafeFileHandle AttachOutput() {
        SafeFileHandle output = CreateFileW("CONOUT$", 0xc0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (output.IsInvalid || !SetHandleInformation(output, 1, 1) || !SetStdHandle(-11, output)) {
            var error = new Win32Exception();
            output.Dispose();
            throw error;
        }
        return output;
    }

    public static async Task<string> Run(string executable, string encodedCommand, bool kitty, string quitOnText = "",
        string keys = "", string nextPrompt = "") {
        using var keyboard = new AnonymousPipeServerStream(PipeDirection.Out);
        using var screen = new AnonymousPipeServerStream(PipeDirection.In);
        Marshal.ThrowExceptionForHR(CreatePseudoConsole(80 | (12 << 16),
            keyboard.ClientSafePipeHandle.DangerousGetHandle(), screen.ClientSafePipeHandle.DangerousGetHandle(), 0, out IntPtr console));
        keyboard.DisposeLocalCopyOfClientHandle();
        screen.DisposeLocalCopyOfClientHandle();
        IntPtr attributes = IntPtr.Zero;
        bool initialized = false;
        IntPtr process = IntPtr.Zero;
        try {
            IntPtr size = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            attributes = Marshal.AllocHGlobal(size);
            initialized = InitializeProcThreadAttributeList(attributes, 1, 0, ref size);
            if (!initialized || !UpdateProcThreadAttribute(attributes, 0, (IntPtr)0x20016, console, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
                throw new Win32Exception();
            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Attributes = attributes };
            var command = new StringBuilder($"\"{executable}\" -NoProfile -EncodedCommand {encodedCommand}");
            if (!CreateProcessW(executable, command, IntPtr.Zero, IntPtr.Zero, false, 0x80000, IntPtr.Zero, null, ref startup, out var child))
                throw new Win32Exception();
            process = child.Process;
            CloseHandle(child.Thread);
            var output = new StringBuilder();
            using var reader = new StreamReader(screen, Encoding.UTF8);
            var buffer = new char[4096];
            bool searched = false;
            bool quit = false;
            int promptStart = 0;
            string pending = "";
            while (true) {
                int count;
                try {
                    count = await reader.ReadAsync(buffer, 0, buffer.Length).WaitAsync(TimeSpan.FromSeconds(10));
                }
                catch (TimeoutException error) {
                    throw new TimeoutException($"Pager timed out. Console output: {output.ToString().Replace("\u001b", "<ESC>")}", error);
                }
                if (count == 0)
                    throw new IOException("Console closed before the pager returned.");
                output.Append(buffer, 0, count);
                pending += new string(buffer, 0, count);
                if (pending.Contains("\u001b[6n")) {
                    keyboard.Write(Encoding.ASCII.GetBytes("\u001b[12;1R"));
                    pending = pending.Replace("\u001b[6n", "");
                }
                if (pending.Contains("\u001b[?u")) {
                    if (kitty)
                        keyboard.Write(Encoding.ASCII.GetBytes("\u001b[?0u"));
                    pending = pending.Replace("\u001b[?u", "");
                }
                if (pending.Contains("\u001b[c")) {
                    keyboard.Write(Encoding.ASCII.GetBytes("\u001b[?1;2c"));
                    pending = pending.Replace("\u001b[c", "");
                }
                pending = pending.Substring(Math.Max(0, pending.Length - 4));
                string text = output.ToString();
                if (!quit && quitOnText.Length != 0 && text.IndexOf(quitOnText, promptStart, StringComparison.Ordinal) >= 0) {
                    keyboard.Write(Encoding.ASCII.GetBytes(keys.Length > 0 ? keys : kitty ? "\u001b[113u" : "q"));
                    quit = nextPrompt.Length == 0;
                    quitOnText = nextPrompt;
                    nextPrompt = keys = "";
                    promptStart = text.Length;
                }
                if (!searched && quitOnText.Length == 0 && text.Contains("Press ? for help") && text.Contains("line 1")) {
                    string search = kitty ? "\u001b[102;5u\u001b[108uine 90\r" : "/line 90\r";
                    keyboard.Write(Encoding.ASCII.GetBytes(search));
                    searched = true;
                }
                if (!quit && text.Contains("line 90") && text.Contains("[1/1]")) {
                    keyboard.Write(Encoding.ASCII.GetBytes(kitty ? "\u001b[113u" : "q"));
                    quit = true;
                }
                if (text.Contains("PAGER-FINISHED"))
                    return text;
            }
        }
        finally {
            if (process != IntPtr.Zero) {
                if (WaitForSingleObject(process, 1000) != 0)
                    TerminateProcess(process, 1);
                CloseHandle(process);
            }
            if (initialized)
                DeleteProcThreadAttributeList(attributes);
            Marshal.FreeHGlobal(attributes);
            ClosePseudoConsole(console);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo {
        internal int Size;
        internal IntPtr Reserved, Desktop, Title;
        internal int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        internal short ShowWindow, ReservedSize;
        internal IntPtr ReservedData, Input, Output, Error, Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo {
        internal IntPtr Process, Thread;
        internal int ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll")] private static extern int CreatePseudoConsole(int size, IntPtr input, IntPtr output, uint flags, out IntPtr console);
    [DllImport("kernel32.dll")] private static extern void ClosePseudoConsole(IntPtr console);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool InitializeProcThreadAttributeList(IntPtr attributes, int count, int flags, ref IntPtr size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool UpdateProcThreadAttribute(IntPtr attributes, int flags, IntPtr attribute, IntPtr value, IntPtr size, IntPtr previous, IntPtr returned);
    [DllImport("kernel32.dll")] private static extern void DeleteProcThreadAttributeList(IntPtr attributes);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(string executable, StringBuilder command, IntPtr processAttributes, IntPtr threadAttributes, bool inherit, int flags, IntPtr environment, string directory, ref StartupInfo startup, out ProcessInfo process);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, int timeout);
    [DllImport("kernel32.dll")] private static extern bool TerminateProcess(IntPtr process, int code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetHandleInformation(SafeFileHandle handle, uint mask, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetStdHandle(int id, SafeFileHandle handle);
}
