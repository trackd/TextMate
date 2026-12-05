using System.Management.Automation.Runspaces;
using System.Reflection;
using Microsoft.PowerShell.Commands;

namespace PSTextMate.Utilities;

internal static class PowerShellOutput {
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly Assembly Engine = typeof(PSObject).Assembly;
    private static readonly FieldInfo? CurrentPipeline = Field("System.Management.Automation.Runspaces.RunspaceBase", "_currentlyRunningPipeline");
    private static readonly FieldInfo? Stopper = Field("System.Management.Automation.Runspaces.LocalPipeline", "_stopper");
    private static readonly FieldInfo? Stack = Field("System.Management.Automation.Runspaces.PipelineStopper", "_stack");
    private static readonly FieldInfo? Commands = Field("System.Management.Automation.Internal.PipelineProcessor", "_commands");
    private static readonly PropertyInfo? Command = Engine.GetType("System.Management.Automation.CommandProcessorBase")?.GetProperty("Command", Instance);
    private static readonly PropertyInfo? ExternalHost = Engine.GetType("System.Management.Automation.Internal.Host.InternalHost")?.GetProperty("ExternalHost", Instance);

    private static FieldInfo? Field(string type, string name) => Engine.GetType(type)?.GetField(name, Instance);

    // PowerShell exposes no public formatting-destination API. Inspect only the active pipeline,
    // not command text or managed stack frames. Unknown engine layouts safely retain captured text.
    internal static bool IsHostOutput() => HostSink() is not null;

    internal static bool IsConsoleOutput() {
        if (HostSink() is not { } sink)
            return false;
        object host = sink.Host;
        if (ExternalHost?.DeclaringType?.IsInstanceOfType(host) == true) {
            if (ExternalHost.GetValue(host) is not { } external)
                return false;
            host = external;
        }
        Type type = host.GetType();
        return type.FullName == "Microsoft.PowerShell.ConsoleHost"
            && type.Assembly.FullName?.StartsWith("Microsoft.PowerShell.ConsoleHost,", StringComparison.Ordinal) == true;
    }

    private static PSCmdlet? HostSink() {
        Runspace? runspace = Runspace.DefaultRunspace;
        if (runspace is null || CurrentPipeline?.DeclaringType?.IsInstanceOfType(runspace) != true)
            return null;
        object? pipeline = CurrentPipeline.GetValue(runspace);
        if (pipeline is null || Stopper?.DeclaringType?.IsInstanceOfType(pipeline) != true)
            return null;
        object? stopper = Stopper.GetValue(pipeline);
        if (stopper is null || Stack?.GetValue(stopper) is not IEnumerable processors)
            return null;
        foreach (object processor in processors) {
            if (Commands?.GetValue(processor) is not IList commands || commands.Count == 0)
                return null;
            foreach (object processorCommand in commands) {
                object? command = Command?.GetValue(processorCommand);
                if (command?.GetType().FullName is "Microsoft.PowerShell.Commands.OutStringCommand"
                    or "Microsoft.PowerShell.Commands.OutFileCommand" or "Microsoft.PowerShell.Commands.OutPrinterCommand")
                    return null;
            }
            object? sink = Command?.GetValue(commands[commands.Count - 1]);
            return sink is OutDefaultCommand or OutHostCommand ? (PSCmdlet)sink : null;
        }
        return null;
    }
}
