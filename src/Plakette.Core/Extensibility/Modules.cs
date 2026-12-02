// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using Plakette.Core.Resources;

namespace Plakette.Core.Extensibility;

/// <summary>
/// Einstieg eines optionalen Moduls (eigene DLL <c>Plakette.Import.*.dll</c> bzw. <c>Plakette.Export.*.dll</c> im
/// Programmordner). Eine öffentliche Klasse mit parameterlosem Konstruktor; Plakette legt sie an und ruft
/// <see cref="Register"/> einmal auf.
/// </summary>
public interface IPlaketteModule
{
    /// <summary>Name des Moduls (Anzeige auf der Seite Info).</summary>
    string Name { get; }

    /// <summary>Meldet die Importer und Exporter des Moduls an.</summary>
    void Register(IModuleRegistry registry);
}

/// <summary>Wo Module ihre Importer und Exporter anmelden.</summary>
public interface IModuleRegistry
{
    /// <summary>Meldet einen Importer an (eine schon angemeldete Kennung wird ersetzt).</summary>
    void AddImporter(ILabelImporter importer);

    /// <summary>Meldet einen Exporter an (eine schon angemeldete Kennung wird ersetzt).</summary>
    void AddExporter(ILabelExporter exporter);
}

/// <summary>Ein Modul, das sich nicht laden ließ.</summary>
/// <param name="Path">Pfad der DLL.</param>
/// <param name="Message">Grund in der Sprache der Oberfläche.</param>
public sealed record ModuleLoadProblem(string Path, string Message);

/// <summary>
/// Die bekannten Importer und Exporter: eingebaute (z. B. ZPL-Import, PDF-Export, von ihren Bausteinen in
/// <see cref="PlaketteModules"/> angemeldet) und die aus optionalen Modulen. Der Kern kennt kein Modul; ohne Modul gibt es
/// dessen Dateiarten einfach nicht.
/// </summary>
public sealed class ModuleCatalog : IModuleRegistry
{
    private readonly Lock _lock = new();
    private readonly List<ILabelImporter> _importers = [];
    private readonly List<ILabelExporter> _exporters = [];
    private readonly List<string> _modules = [];
    private readonly List<ModuleLoadProblem> _problems = [];

    /// <summary>Die Importer in der Reihenfolge der Anmeldung.</summary>
    public IReadOnlyList<ILabelImporter> Importers
    {
        get { lock (_lock) return [.. _importers]; }
    }

    /// <summary>Die Exporter in der Reihenfolge der Anmeldung.</summary>
    public IReadOnlyList<ILabelExporter> Exporters
    {
        get { lock (_lock) return [.. _exporters]; }
    }

    /// <summary>Namen der geladenen Module.</summary>
    public IReadOnlyList<string> Modules
    {
        get { lock (_lock) return [.. _modules]; }
    }

    /// <summary>Module, die sich nicht laden ließen.</summary>
    public IReadOnlyList<ModuleLoadProblem> Problems
    {
        get { lock (_lock) return [.. _problems]; }
    }

    /// <inheritdoc/>
    public void AddImporter(ILabelImporter importer)
    {
        ArgumentNullException.ThrowIfNull(importer);
        lock (_lock)
        {
            _importers.RemoveAll(i => string.Equals(i.Id, importer.Id, StringComparison.OrdinalIgnoreCase));
            _importers.Add(importer);
        }
    }

    /// <inheritdoc/>
    public void AddExporter(ILabelExporter exporter)
    {
        ArgumentNullException.ThrowIfNull(exporter);
        lock (_lock)
        {
            _exporters.RemoveAll(e => string.Equals(e.Id, exporter.Id, StringComparison.OrdinalIgnoreCase));
            _exporters.Add(exporter);
        }
    }

    /// <summary>Der erste Importer, der die Datei lesen kann (Endung passt und <see cref="ILabelImporter.CanImport"/>); null = keiner.</summary>
    public ILabelImporter? FindImporter(string fileName, ReadOnlySpan<byte> header)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        foreach (var importer in Importers)
        {
            if (!importer.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase)) continue;
            bool can;
            try
            {
                can = importer.CanImport(fileName, header);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Trace.TraceWarning($"Plakette: Importer {importer.Id} prüft {extension} nicht: {ex.GetType().Name}");
                can = false;
            }
            if (can) return importer;
        }
        return null;
    }

    /// <summary>Der Exporter für die Endung; null = keiner.</summary>
    public ILabelExporter? FindExporter(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        var extension = Path.GetExtension(fileName);
        return Exporters.FirstOrDefault(e => e.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Lädt die Module aus <paramref name="directory"/> (<c>Plakette.Import.*.dll</c>, <c>Plakette.Export.*.dll</c>), jedes in
    /// einen eigenen Ladekontext; Plakette.Core und was die App schon geladen hat, teilen sie mit der App. Wirft nicht:
    /// Probleme stehen in <see cref="Problems"/>. Nur der Programmordner ist vorgesehen (nicht beschreibbar für Benutzer).
    /// Module, die die App fest eingebaut hat (<see cref="IsBuiltIn"/>), lädt es nicht noch einmal: ihren Importer meldet die
    /// App beim Start selbst an.
    /// </summary>
    public void LoadFrom(string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        string[] files;
        try
        {
            files = [.. ModulePatterns.SelectMany(p => Directory.EnumerateFiles(directory, p)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Trace.TraceWarning($"Plakette: Modulordner nicht lesbar: {ex.GetType().Name}");
            return;
        }
        foreach (var file in files.Where(f => !IsBuiltIn(f))) LoadModule(file);
    }

    /// <summary>Kennzeichnung eingebauter Module: <c>[assembly: AssemblyMetadata("Plakette.Module", "built-in")]</c>.</summary>
    public const string BuiltInMetadataKey = "Plakette.Module";

    /// <summary>Wert von <see cref="BuiltInMetadataKey"/> für eingebaute Module.</summary>
    public const string BuiltInMetadataValue = "built-in";

    /// <summary>
    /// Ist die DLL ein Modul, das die App fest eingebaut hat (Kennzeichnung <see cref="BuiltInMetadataKey"/>)? Liest nur die
    /// Metadaten, ohne die Assembly zu laden; nicht lesbare Dateien gelten als nicht eingebaut (dann meldet
    /// <see cref="LoadModule"/> das Problem).
    /// </summary>
    public static bool IsBuiltIn(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata) return false;
            var reader = pe.GetMetadataReader();
            if (!reader.IsAssembly) return false;
            foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
            {
                var attribute = reader.GetCustomAttribute(handle);
                if (attribute.Constructor.Kind != HandleKind.MemberReference) continue;
                var constructor = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
                if (constructor.Parent.Kind != HandleKind.TypeReference) continue;
                var type = reader.GetTypeReference((TypeReferenceHandle)constructor.Parent);
                if (reader.GetString(type.Name) != nameof(AssemblyMetadataAttribute) || reader.GetString(type.Namespace) != "System.Reflection") continue;
                var blob = reader.GetBlobReader(attribute.Value);
                if (blob.ReadUInt16() != 1) continue;
                if (blob.ReadSerializedString() == BuiltInMetadataKey && blob.ReadSerializedString() == BuiltInMetadataValue) return true;
            }
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException or InvalidOperationException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Namensmuster der Module im Programmordner.</summary>
    public static IReadOnlyList<string> ModulePatterns { get; } = ["Plakette.Import.*.dll", "Plakette.Export.*.dll"];

    /// <summary>Lädt ein Modul aus einer DLL; Probleme stehen in <see cref="Problems"/>.</summary>
    public void LoadModule(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        string name = Path.GetFileName(path);
        Assembly assembly;
        try
        {
            assembly = new ModuleLoadContext(Path.GetFullPath(path)).LoadFromAssemblyPath(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is IOException or BadImageFormatException or UnauthorizedAccessException or ArgumentException or FileLoadException)
        {
            Problem(path, string.Format(CultureInfo.CurrentCulture, Strings.Core_Module_LoadFailed, name, ex.GetType().Name));
            return;
        }

        Type[] types;
        try
        {
            types = assembly.GetExportedTypes();
        }
        catch (Exception ex) when (ex is ReflectionTypeLoadException or FileNotFoundException or FileLoadException or TypeLoadException)
        {
            Problem(path, string.Format(CultureInfo.CurrentCulture, Strings.Core_Module_LoadFailed, name, ex.GetType().Name));
            return;
        }
        var entries = types.Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IPlaketteModule).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null).ToList();
        if (entries.Count == 0)
        {
            Problem(path, string.Format(CultureInfo.CurrentCulture, Strings.Core_Module_NoEntryPoint, name));
            return;
        }
        foreach (var type in entries)
        {
            try
            {
                var module = (IPlaketteModule)Activator.CreateInstance(type)!;
                module.Register(this);
                lock (_lock) _modules.Add(module.Name);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Die Meldung des Moduls kann Geheimnisse enthalten: nur der Typ der Ausnahme
                Problem(path, string.Format(CultureInfo.CurrentCulture, Strings.Core_Module_RegisterFailed, name, ex.GetType().Name));
            }
        }
    }

    private void Problem(string path, string message)
    {
        Trace.TraceWarning($"Plakette: Modul {Path.GetFileName(path)}: {message}");
        lock (_lock) _problems.Add(new ModuleLoadProblem(path, message));
    }

    /// <summary>
    /// Ladekontext eines Moduls: eigene Abhängigkeiten aus seinem Ordner (über seine <c>.deps.json</c>), alles, was die App
    /// schon kennt (Plakette.Core, SkiaSharp …), aus dem Standardkontext – so passen die Schnittstellen zusammen.
    /// </summary>
    private sealed class ModuleLoadContext(string path) : AssemblyLoadContext(Path.GetFileNameWithoutExtension(path))
    {
        private readonly AssemblyDependencyResolver _resolver = new(path);

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (Default.Assemblies.Any(a => AssemblyName.ReferenceMatchesDefinition(a.GetName(), assemblyName))) return null;
            if (assemblyName.Name is { } simple && simple.StartsWith("Plakette.Core", StringComparison.OrdinalIgnoreCase)) return null;
            return _resolver.ResolveAssemblyToPath(assemblyName) is { } file ? LoadFromAssemblyPath(file) : null;
        }

        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName) =>
            _resolver.ResolveUnmanagedDllToPath(unmanagedDllName) is { } file ? LoadUnmanagedDllFromPath(file) : IntPtr.Zero;
    }
}

/// <summary>
/// Der Katalog des laufenden Programms: beim ersten Zugriff die Module aus dem Programmordner
/// (<see cref="AppContext.BaseDirectory"/>). Eingebaute Importer und Exporter meldet ihr Baustein beim Start der App mit
/// <see cref="ModuleCatalog.AddImporter"/> bzw. <see cref="ModuleCatalog.AddExporter"/> an; Tests setzen mit
/// <see cref="Use"/> einen eigenen Katalog.
/// </summary>
public static class PlaketteModules
{
    private static ModuleCatalog? s_current;

    /// <summary>Der Katalog (beim ersten Zugriff geladen).</summary>
    public static ModuleCatalog Current
    {
        get
        {
            var current = Volatile.Read(ref s_current);
            if (current is not null) return current;
            var created = new ModuleCatalog();
            created.LoadFrom(AppContext.BaseDirectory);
            return Interlocked.CompareExchange(ref s_current, created, null) ?? created;
        }
    }

    /// <summary>Setzt den Katalog (App-Start, Tests).</summary>
    public static void Use(ModuleCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        Volatile.Write(ref s_current, catalog);
    }
}
