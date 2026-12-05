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

    private static FieldInfo? Field(string type, string name) => Engine.GetType(type)?.GetField(name, Instance);

    // PowerShell exposes no public formatting-destination API. Inspect only the active pipeline,
    // not command text or managed stack frames. Unknown engine layouts safely retain captured text.
    internal static bool IsHostOutput() {
        Runspace? runspace = Runspace.DefaultRunspace;
        if (runspace is null || CurrentPipeline?.DeclaringType?.IsInstanceOfType(runspace) != true)
            return false;
        object? pipeline = CurrentPipeline.GetValue(runspace);
        if (pipeline is null || Stopper?.DeclaringType?.IsInstanceOfType(pipeline) != true)
            return false;
        object? stopper = Stopper.GetValue(pipeline);
        if (stopper is null || Stack?.GetValue(stopper) is not IEnumerable processors)
            return false;
        foreach (object processor in processors) {
            if (Commands?.GetValue(processor) is not IList commands || commands.Count == 0)
                return false;
            object? sink = Command?.GetValue(commands[commands.Count - 1]);
            return sink is OutDefaultCommand or OutHostCommand;
        }
        return false;
    }
}
