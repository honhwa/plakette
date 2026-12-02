// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Plakette.Core.Extensibility;
using Plakette.Import.NiceLabel.Security;
using Plakette.Import.NiceLabel.Serialization;
using N = Plakette.Import.NiceLabel.Model;
using P = Plakette.Core.Model;

namespace Plakette.Import.NiceLabel.Mapping;

/// <summary>Zustand einer Abbildung Zwischenmodell → Plakette 0.2: Dokument, Bericht, Kennungen, Rohdaten.</summary>
internal sealed class MapContext
{
    /// <summary>Feldname der Rohdaten der Quelle in <c>Extra</c> (Spezifikation 0.2 §4.1).</summary>
    internal const string RawKey = "x-nicelabel";

    private static readonly JsonSerializerOptions RawJson = CreateRawOptions();

    internal MapContext(ImportReport report, CultureInfo culture, SecretScrubber scrubber, CancellationToken cancellation)
    {
        Report = report;
        Culture = culture;
        Scrubber = scrubber;
        Cancellation = cancellation;
    }

    internal P.LabelDocument Document { get; } = new() { Labels = [] };
    internal ImportReport Report { get; }
    internal CultureInfo Culture { get; }
    internal SecretScrubber Scrubber { get; }
    internal CancellationToken Cancellation { get; }

    /// <summary>Formularkennungen nach Quell-Id (für Druckformular und Startformular).</summary>
    internal Dictionary<Guid, string> FormIds { get; } = [];

    /// <summary>Etikettkennungen nach Quell-Id (Verweise in Formularaktionen).</summary>
    internal Dictionary<Guid, string> LabelIds { get; } = [];

    /// <summary>Namen aller abgebildeten Datenquellen nach Quell-Id (erster Eintrag gilt; Formulare, Aktionen an Variablen).</summary>
    internal Dictionary<Guid, string> DataSourceNames { get; } = [];

    // ------------------------------------------------------------ Bericht

    internal void Taken(string code, string? location, string? itemId = null, params string[] args) => Add(ImportOutcome.Taken, code, location, itemId, args);

    internal void Approx(string code, string? location, string? itemId = null, params string[] args) => Add(ImportOutcome.Approximated, code, location, itemId, args);

    internal void Missing(string code, string? location, string? itemId = null, params string[] args) => Add(ImportOutcome.Missing, code, location, itemId, args);

    internal void Add(ImportOutcome outcome, string code, string? location, string? itemId, string[] args)
    {
        Cancellation.ThrowIfCancellationRequested();
        Report.Add(outcome, code, location is null ? null : Scrubber.Scrub(location), itemId, args.Select(a => Scrubber.Scrub(a ?? "")).ToArray());
    }

    // ------------------------------------------------------------ Zahlen und Texte

    /// <summary>Mikrometer → Millimeter.</summary>
    internal static double Mm(double micrometer) => double.IsFinite(micrometer) ? Math.Round(micrometer / 1000.0, 6) : 0;

    /// <summary>Punkt (Schriftgröße) → Millimeter.</summary>
    internal static double PtToMm(double pt) => double.IsFinite(pt) ? Math.Round(pt * 25.4 / 72.0, 6) : 0;

    /// <summary>Zahl für Berichtswerte (invariant, kurz).</summary>
    internal static string Num(double value) => Math.Round(value, 3).ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Ganze Zahl für Berichtswerte.</summary>
    internal static string Num(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Farbe der Quelle (AARRGGBB) → Plakette (<c>#RRGGBB</c> bzw. <c>#AARRGGBB</c>); Schwarz und Ungültiges → null.</summary>
    internal static string? Color(string? aarrggbb)
    {
        if (string.IsNullOrEmpty(aarrggbb)) return null;
        var hex = aarrggbb.Trim().TrimStart('#');
        if (hex.Length == 6) hex = "FF" + hex;
        if (hex.Length != 8 || !uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var argb)) return null;
        if (argb == 0xFF000000) return null;
        return (argb >> 24) == 0xFF ? "#" + hex[2..].ToUpperInvariant() : "#" + hex.ToUpperInvariant();
    }

    // ------------------------------------------------------------ Kennungen

    /// <summary>
    /// Deterministische Objektkennung (8 Hex-Zeichen) aus der Quell-Id; gleiche Datei → gleiche Kennungen. Kollisionen im
    /// Etikett werden aufgelöst (DF-381: neue Kennungen, Zuordnung alt → neu in den Rohdaten).
    /// </summary>
    internal static string ItemId(Guid source, HashSet<string> used, int fallbackSeed)
    {
        var seed = source == Guid.Empty ? Encoding.UTF8.GetBytes("item-" + fallbackSeed.ToString(CultureInfo.InvariantCulture)) : source.ToByteArray();
        for (var attempt = 0; ; attempt++)
        {
            var bytes = SHA256.HashData([.. seed, .. BitConverter.GetBytes(attempt)]);
            var id = Convert.ToHexStringLower(bytes, 0, 4);
            if (used.Add(id)) return id;
        }
    }

    // ------------------------------------------------------------ Rohdaten

    /// <summary>Legt Rohdaten der Quelle unter <see cref="RawKey"/> ab (leere Sammlungen und null werden weggelassen).</summary>
    internal static void SetRaw(Func<Dictionary<string, JsonElement>?> get, Action<Dictionary<string, JsonElement>?> set, RawBag raw)
    {
        if (raw.IsEmpty) return;
        var extra = get() ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var values = new SortedDictionary<string, object>(StringComparer.Ordinal);
        // Schon vorhandene Rohdaten (z. B. Schrift vor den gemeinsamen Eigenschaften) zusammenführen
        if (extra.TryGetValue(RawKey, out var existing) && existing.ValueKind == JsonValueKind.Object)
            foreach (var p in existing.EnumerateObject()) values[p.Name] = p.Value.Clone();
        foreach (var (key, value) in raw.Values) values[key] = value;
        extra[RawKey] = JsonSerializer.SerializeToElement(values, RawJson);
        set(extra);
    }

    private static JsonSerializerOptions CreateRawOptions()
    {
        var o = ImportJson.Options(includeBinary: false);
        o.WriteIndented = false;
        o.TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver();
        o.MakeReadOnly();
        return o;
    }
}

/// <summary>Sammelt Rohdaten eines Elements (nur gesetzte Werte, sortiert für stabile Dateien).</summary>
internal sealed class RawBag
{
    internal SortedDictionary<string, object> Values { get; } = new(StringComparer.Ordinal);

    internal bool IsEmpty => Values.Count == 0;

    /// <summary>Fügt einen Wert an; null, leere Texte und leere Listen werden weggelassen.</summary>
    internal RawBag Add(string key, object? value)
    {
        switch (value)
        {
            case null:
            case string { Length: 0 }:
            case System.Collections.ICollection { Count: 0 }:
                return this;
            default:
                Values[key] = value;
                return this;
        }
    }

    /// <summary>Fügt einen Wert nur an, wenn er vom Standard abweicht.</summary>
    internal RawBag AddIf<T>(string key, T value, T standard)
    {
        if (!EqualityComparer<T>.Default.Equals(value, standard)) Add(key, value);
        return this;
    }

    /// <summary>Unbekannte Elemente der Quelle (als XML-Text, ohne verschlüsselte Inhalte).</summary>
    internal RawBag Unknown(List<N.RawElement>? unknown) => Add("unknown", unknown?.Select(u => new { u.Element, u.Type, u.Xml }).ToList());
}
