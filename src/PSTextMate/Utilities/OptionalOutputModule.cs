using System.Management.Automation.Runspaces;
using System.Reflection;

namespace PSTextMate.Utilities;

/// <summary>Loads an installed consumer only when its native output is explicitly requested.</summary>
internal static class OptionalOutputModule {
    private sealed class Probes {
        internal readonly Dictionary<OutputFormat, Probe> Formats = [];
    }
    private readonly record struct Probe(int AssemblyCount, Assembly? Framework, PSModuleInfo Module);
    private static readonly ConditionalWeakTable<Runspace, Probes> Runspaces = new();

    internal static void Ensure(OutputFormat format, int assemblyCount) {
        if (OutputAdapter.For(format) is not { } native)
            return;
        Runspace? runspace = Runspace.DefaultRunspace;
        if (runspace is null)
            return;
        Probes probes = Runspaces.GetValue(runspace, static _ => new());
        lock (probes) {
            using var pipeline = PowerShell.Create(RunspaceMode.CurrentRunspace);
            pipeline.AddCommand("Microsoft.PowerShell.Core\\Get-Module").AddParameter("Name", native.Module);
            Collection<PSObject> modules = pipeline.Invoke();
            // Module switches can reuse assemblies, so the assembly count alone cannot identify the consumer.
            PSModuleInfo? module = modules.Count == 1 ? modules[0].BaseObject as PSModuleInfo : null;
            if (module is not null && probes.Formats.TryGetValue(format, out Probe previous)
                && ReferenceEquals(previous.Module, module) && previous.AssemblyCount == assemblyCount
                && ReferenceEquals(previous.Framework, OutputRenderer.PreferredFramework(format)) && OutputRenderer.IsRendererReady(format))
                return;
            EnsureCore(format, native, pipeline, modules);
            if (module is not null)
                probes.Formats[format] = new(AppDomain.CurrentDomain.GetAssemblies().Length, OutputRenderer.PreferredFramework(format), module);
        }
    }

    private static void EnsureCore(OutputFormat format, OutputAdapter native, PowerShell pipeline, Collection<PSObject> modules) {
        (string framework, string module) = (native.Framework, native.Module);
        try {
            if (modules.Count == 0) {
                pipeline.Commands.Clear();
                pipeline.AddCommand("Microsoft.PowerShell.Core\\Get-Module").AddParameter("Name", module).AddParameter("ListAvailable");
                if (pipeline.Invoke().Count == 0)
                    return;
                pipeline.Commands.Clear();
                pipeline.Streams.Error.Clear();
                pipeline.AddCommand("Microsoft.PowerShell.Core\\Import-Module").AddParameter("Name", module)
                    .AddParameter("PassThru").AddParameter("ErrorAction", ActionPreference.Stop);
                modules = pipeline.Invoke();
            }
            foreach (PSObject value in modules) {
                if (value.BaseObject is not PSModuleInfo info)
                    continue;
                string root = Path.GetFullPath(info.ModuleBase) + Path.DirectorySeparatorChar;
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies()) {
                    if (assembly.IsDynamic || assembly.GetName().Name != framework || string.IsNullOrEmpty(assembly.Location))
                        continue;
                    if (assembly.Location.StartsWith(root, StringComparison.OrdinalIgnoreCase)) {
                        OutputRenderer.PreferFramework(format, assembly);
                        return;
                    }
                }
            }
        }
        catch (RuntimeException error) when (error.ErrorRecord.FullyQualifiedErrorId.StartsWith("Modules_ModuleNotFound", StringComparison.Ordinal)) {
            // A package built with -Renderer may supply the framework without a PowerShell consumer.
        }
    }
}
