// SPDX-License-Identifier: MIT
namespace Plakette.Core.Extensibility;

/// <summary>
/// Ein geheimer Wert (z. B. ein Passwort, das ein Import-Modul überschreiben lässt). <see cref="ToString"/> zeigt ihn nie;
/// lesen lässt er sich nur über <see cref="Use{T}"/>. Er gehört nie in Logs, Berichte, Meldungen oder Ausnahmen.
/// </summary>
public sealed class SecretValue : IDisposable
{
    private char[] _value;
    private bool _disposed;

    /// <summary>Übernimmt eine Kopie von <paramref name="value"/>.</summary>
    public SecretValue(ReadOnlySpan<char> value) => _value = value.ToArray();

    /// <summary>Länge in Zeichen (0 nach <see cref="Dispose"/>).</summary>
    public int Length => _value.Length;

    /// <summary>Gibt den Wert an <paramref name="use"/> weiter, ohne ihn als <see cref="string"/> herauszugeben.</summary>
    public T Use<T>(Func<ReadOnlySpan<char>, T> use)
    {
        ArgumentNullException.ThrowIfNull(use);
        ObjectDisposedException.ThrowIf(_disposed, this);
        return use(_value);
    }

    /// <summary>Überschreibt den Wert im Speicher.</summary>
    public void Dispose()
    {
        Array.Clear(_value);
        _value = [];
        _disposed = true;
    }

    /// <summary>Nie der Wert selbst.</summary>
    public override string ToString() => "***";
}

/// <summary>Liefert geheime Werte an Module (nur lesen, je Modul und Schlüssel).</summary>
public interface ISecretSource
{
    /// <summary>Der Wert für <paramref name="moduleId"/> und <paramref name="key"/>; null = nicht gesetzt (das Modul nimmt seinen Standard).</summary>
    SecretValue? Get(string moduleId, string key);
}

/// <summary>
/// Speicher für geheime Werte, die der Benutzer in den Einstellungen überschreiben kann: von außen nur schreiben und
/// löschen, lesen nur über <see cref="ISecretSource"/> durch das Modul. Die dauerhafte Ablage (geschützt durch das System,
/// nie im Klartext in <c>einstellungen.json</c>) baut B18; bis dahin gilt <see cref="MemorySecretStore"/>.
/// </summary>
public interface IModuleSecretStore : ISecretSource
{
    /// <summary>Setzt den Wert (eine Kopie wird gehalten).</summary>
    void Set(string moduleId, string key, ReadOnlySpan<char> value);

    /// <summary>Löscht den Wert; danach gilt der Standard des Moduls.</summary>
    void Remove(string moduleId, string key);

    /// <summary>Ist ein Wert gesetzt? (Für die Anzeige „überschrieben“, ohne den Wert zu zeigen.)</summary>
    bool Contains(string moduleId, string key);
}

/// <summary>
/// Mehrere Quellen geheimer Werte hintereinander: der erste gesetzte Wert gilt (z. B. ein eben eingegebenes Passwort vor
/// den gemerkten Werten, oder <c>--passwort-datei</c> vor der geschützten Ablage).
/// </summary>
public sealed class LayeredSecretSource : ISecretSource
{
    private readonly ISecretSource?[] _sources;

    /// <summary>Die Quellen in der Reihenfolge, in der sie gefragt werden (null wird übergangen).</summary>
    public LayeredSecretSource(params ISecretSource?[] sources) => _sources = sources ?? [];

    /// <inheritdoc/>
    public SecretValue? Get(string moduleId, string key)
    {
        foreach (var source in _sources)
        {
            if (source?.Get(moduleId, key) is { } value) return value;
        }
        return null;
    }
}

/// <summary>Geheime Werte nur im Speicher dieses Laufs.</summary>
public sealed class MemorySecretStore : IModuleSecretStore
{
    private readonly Dictionary<(string, string), char[]> _values = new();
    private readonly Lock _lock = new();

    /// <inheritdoc/>
    public void Set(string moduleId, string key, ReadOnlySpan<char> value)
    {
        lock (_lock)
        {
            Remove(moduleId, key);
            _values[Key(moduleId, key)] = value.ToArray();
        }
    }

    /// <inheritdoc/>
    public void Remove(string moduleId, string key)
    {
        lock (_lock)
        {
            if (_values.Remove(Key(moduleId, key), out var old)) Array.Clear(old);
        }
    }

    /// <inheritdoc/>
    public bool Contains(string moduleId, string key)
    {
        lock (_lock) return _values.ContainsKey(Key(moduleId, key));
    }

    /// <inheritdoc/>
    public SecretValue? Get(string moduleId, string key)
    {
        lock (_lock) return _values.TryGetValue(Key(moduleId, key), out var value) ? new SecretValue(value) : null;
    }

    private static (string, string) Key(string moduleId, string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(moduleId);
        ArgumentException.ThrowIfNullOrEmpty(key);
        return (moduleId.ToLowerInvariant(), key.ToLowerInvariant());
    }
}
