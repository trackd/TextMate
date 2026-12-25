using System.Reflection;
using System.Runtime.Loader;

namespace PSTextMate.Rendering;

/// <summary>Settings shared with optional renderers without referencing their framework types.</summary>
public readonly record struct RendererOptions(bool Alternate = false, string? BaseDirectory = null, int Width = 80, bool? ConstrainWidth = null, int Height = 0) {
    /// <summary>Apply the theme background to text without an explicit background.</summary>
    public bool Background { get; init; }
    internal bool SuppressImages { get; init; }
}

/// <summary>Converts shared documents to native UI output objects.</summary>
public interface IOutputRenderer {
    object Render(HighlightedDocument document, RendererOptions options);
}

/// <summary>Native output retaining its current shared presentation after container layout.</summary>
public interface ITextMateOutput {
    HighlightedDocument Document { get; }
}

/// <summary>Loads rendering integrations only when explicitly requested.</summary>
public static class OutputRenderer {
    /// <summary>Gets the shared presentation retained by any TextMate output format.</summary>
    public static HighlightedDocument GetDocument(object value) {
        ArgumentNullException.ThrowIfNull(value);
        while (value is PSObject wrapper)
            value = wrapper.BaseObject;
        return TryGetDocument(value, out HighlightedDocument? document) ? document!
            : throw new ArgumentException("The value is not a TextMate output object.", nameof(value));
    }

    private static readonly ConcurrentDictionary<OutputFormat, Lazy<IOutputRenderer>> Renderers = new();
    private static readonly ConcurrentDictionary<OutputFormat, Assembly> Frameworks = new();
    private static readonly ConcurrentDictionary<OutputFormat, Assembly> BoundFrameworks = new();
    private static readonly ConditionalWeakTable<object, HighlightedDocument> Documents = [];

    internal static void PreferFramework(OutputFormat format, Assembly assembly) {
        if (Frameworks.TryGetValue(format, out Assembly? previous) && ReferenceEquals(previous, assembly))
            return;
        Frameworks[format] = assembly;
        Renderers.TryRemove(format, out _);
    }

    public static object Render(HighlightedDocument document, OutputFormat format, RendererOptions options = default) {
        ArgumentNullException.ThrowIfNull(document);
        if (format is OutputFormat.Native or OutputFormat.PlainText or OutputFormat.Html) {
            if (format == OutputFormat.PlainText)
                options = options with { SuppressImages = true };
            document = DocumentPresentation.Prepare(document, options);
            return format switch {
                OutputFormat.Html => document.ToHtml(),
                OutputFormat.PlainText => document.ToPlainText(),
                _ => document
            };
        }
        if (OutputAdapter.For(format) is not null)
            EnsureConsumer(format, AppDomain.CurrentDomain.GetAssemblies().Length);
        object result;
        result = Get(format).Render(document, options);
        if (result is not ITextMateOutput)
            Documents.AddOrUpdate(result, DocumentPresentation.Prepare(document, options));
        return result;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void EnsureConsumer(OutputFormat format, int assemblyCount) => OptionalOutputModule.Ensure(format, assemblyCount);

    internal static bool IsRendererReady(OutputFormat format) => Renderers.TryGetValue(format, out Lazy<IOutputRenderer>? renderer) && renderer.IsValueCreated;

    internal static Assembly? PreferredFramework(OutputFormat format) => Frameworks.GetValueOrDefault(format);

    internal static bool TryGetDocument(object value, out HighlightedDocument? document) {
        if (value is TextContent content) {
            document = content.ToDocument();
            return true;
        }
        if (value is HighlightedDocument existing) {
            document = existing;
            return true;
        }
        if (value is ITextMateOutput native) {
            document = native.Document;
            return true;
        }
        return Documents.TryGetValue(value, out document);
    }

    /// <summary>PowerShell displays native outputs through their common presentation, retaining native pipeline types.</summary>
    public static string Format(object value) {
        while (value is PSObject wrapper)
            value = wrapper.BaseObject;
        return TryGetDocument(value, out HighlightedDocument? document)
            ? TextRenderer.Format(document!)
            : value.ToString() ?? string.Empty;
    }

    /// <summary>
    /// PowerShell formatting entry point. Like a Spectre renderable, the document is laid out at the width
    /// available when it is displayed; an explicit -Width only caps that width.
    /// </summary>
    public static string Format(object value, int availableWidth) => Format(value, availableWidth, terminalGraphics: false);

    /// <summary>Allows the host formatter to render terminal graphics directly, outside PowerShell's text wrapping.</summary>
    public static string Format(object value, int availableWidth, bool terminalGraphics) {
        ArgumentOutOfRangeException.ThrowIfLessThan(availableWidth, 1);
        while (value is PSObject wrapper)
            value = wrapper.BaseObject;
        if (value is TextContent content)
            return TextRenderer.Format(content.Layout(availableWidth), terminalGraphics);
        return TryGetDocument(value, out HighlightedDocument? document)
            ? TextRenderer.Format(LayoutForDisplay(document!, availableWidth), terminalGraphics)
            : value.ToString() ?? string.Empty;
    }

    internal static HighlightedDocument LayoutForDisplay(HighlightedDocument document, int availableWidth) {
        if (document.Content is not null)
            return DocumentPresentation.Prepare(document, document.LayoutOptions with { Width = availableWidth });
        if (document.LayoutSource is not null) {
            RendererOptions options = document.LayoutOptions;
            bool constrained = options.ConstrainWidth ?? (options.Width > 0);
            int width = constrained && options.Width > 0 ? Math.Min(availableWidth, options.Width) : availableWidth;
            if (width == options.Width)
                return document;
        }
        else if (document.IsPresented) {
            return document;
        }
        return new TextMateView(document).Layout(availableWidth);
    }

    internal static IOutputRenderer Get(OutputFormat format) {
        if (OutputAdapter.For(format) is null)
            throw new ArgumentOutOfRangeException(nameof(format));
        Lazy<IOutputRenderer> renderer = Renderers.GetOrAdd(format, static key => new Lazy<IOutputRenderer>(() => Load(key)));
        try {
            return renderer.Value;
        }
        catch {
            // Installing/importing an optional runtime after a failed request must allow a retry.
            Renderers.TryRemove(new KeyValuePair<OutputFormat, Lazy<IOutputRenderer>>(format, renderer));
            throw;
        }
    }

    private static IOutputRenderer Load(OutputFormat format) {
        OutputAdapter native = OutputAdapter.For(format)!;
        Assembly core = typeof(OutputRenderer).Assembly;
        AssemblyLoadContext context = AssemblyLoadContext.GetLoadContext(core)!;
        Frameworks.TryGetValue(format, out Assembly? preferred);
        if (preferred is not null && BoundFrameworks.TryGetValue(format, out Assembly? bound)
            && !ReferenceEquals(preferred, bound)) {
            throw new InvalidOperationException($"{native.Framework} is already bound to another loaded copy. Restart PowerShell after changing the {native.Module} runtime.");
        }
        if (preferred is not null)
            ALC.LoadContext.PreferFramework(preferred, native.FrameworkPrefix);
        AssemblyName frameworkName = new(native.Framework);
        foreach (AssemblyName reference in core.GetReferencedAssemblies()) {
            if (reference.Name == native.Framework) {
                frameworkName = reference;
                break;
            }
        }
        Assembly framework;
        try {
            framework = context.LoadFromAssemblyName(frameworkName);
        }
        catch (FileNotFoundException error) {
            throw new InvalidOperationException($"{format} output requires {native.Framework}. Install/import the {native.Module} module, or build TextMate with -Renderer {format} to bundle the runtime.", error);
        }
        if (preferred is not null && !ReferenceEquals(preferred, framework)) {
            throw new InvalidOperationException($"{native.Framework} is already bound to another loaded copy. Restart PowerShell after changing the {native.Module} runtime.");
        }
        BoundFrameworks.TryAdd(format, framework);
        return (IOutputRenderer)Activator.CreateInstance(core.GetType(native.RendererType, throwOnError: true)!, nonPublic: true)!;
    }
}
