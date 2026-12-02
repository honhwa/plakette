// SPDX-License-Identifier: MIT
using System.Text;
using System.Xml.Linq;
using Plakette.Import.NiceLabel.Model;
using Plakette.Import.NiceLabel.Reporting;
using Plakette.Import.NiceLabel.Security;

namespace Plakette.Import.NiceLabel.Xml;

/// <summary>Zustand eines Imports: Bericht, Grenzwerte, Symboltabelle für den zweiten Durchlauf.</summary>
internal sealed class ReadContext
{
    private readonly Dictionary<Guid, (RefTargetKind Kind, string Name)> _symbols = [];
    private readonly List<(Ref Ref, string Location, string Subject)> _pending = [];
    private readonly Dictionary<(string Type, string Prop), (int Count, string FirstLocation)> _assumed = [];
    private int _items;

    internal ReadContext(ImportReport report, ImportOptions options, SecretScrubber scrubber, CancellationToken ct)
    {
        Report = report;
        Options = options;
        Limits = options.Limits;
        Scrubber = scrubber;
        Cancellation = ct;
    }

    internal ImportReport Report { get; }
    internal ImportOptions Options { get; }
    internal ImportLimits Limits { get; }
    internal SecretScrubber Scrubber { get; private set; }
    internal CancellationToken Cancellation { get; }

    /// <summary>Name des aktuell gelesenen Container-Eintrags (für Ortsangaben).</summary>
    internal string Entry { get; set; } = "";

    /// <summary>Modellversion der Datei (Manifest <c>FileVersion</c>).</summary>
    internal int FileVersion { get; set; } = 1;

    /// <summary>Alle (Eigenschaft, Klasse)-Paare, die ein Reader nachgeschlagen hat (Abdeckungstest).</summary>
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<(string, string), byte> LookedUp = new();

    /// <summary>
    /// Das Containerpasswort, erst bei Bedarf geholt (<see cref="ImportOptions.ResolveZipPassword"/>); ein nachgeladener Wert
    /// wird ab sofort aus Bericht, Log und Meldungen entfernt.
    /// </summary>
    internal string? ZipPassword()
    {
        bool known = !string.IsNullOrEmpty(Options.ZipPassword);
        var password = Options.ResolveZipPassword();
        if (!known && password is not null)
        {
            Scrubber = Scrubber.With(password);
            Report.Scrubber = Scrubber;
        }
        return password;
    }

    /// <summary>Ablaufmeldung (bereinigt).</summary>
    internal void Log(string message) => Options.Log?.Invoke(Scrubber.Scrub(message));

    /// <summary>Zählt ein gelesenes Element; prüft Grenzwert und Zeitlimit.</summary>
    internal void CountItem()
    {
        Cancellation.ThrowIfCancellationRequested();
        if (++_items > Limits.MaxItems)
            throw new ImportAbortException(ImportFailure.LimitExceeded, $"Zu viele Elemente (mehr als {Limits.MaxItems}).");
    }

    /// <summary>Ortsangabe „Eintrag: /Pfad[n]“ eines Elements.</summary>
    internal string Locate(XElement e, string? name = null)
    {
        var parts = new List<string>();
        for (var cur = e; cur?.Parent is not null; cur = cur.Parent)
        {
            var same = cur.Parent.Elements(cur.Name).ToList();
            parts.Add(same.Count > 1 ? $"{cur.Name.LocalName}[{same.IndexOf(cur) + 1}]" : cur.Name.LocalName);
        }
        parts.Reverse();
        var path = "/" + string.Join('/', parts);
        var loc = string.IsNullOrEmpty(Entry) ? path : $"{Entry}: {path}";
        return name is null ? loc : $"{loc} („{name}“)";
    }

    /// <summary>Merkt einen fehlenden Wert mit nur angenommenem Standard (sammelnd berichtet).</summary>
    internal void NoteAssumed(PropSpec spec, XElement owner)
    {
        var key = (spec.Type, spec.Name);
        _assumed[key] = _assumed.TryGetValue(key, out var v) ? (v.Count + 1, v.FirstLocation) : (1, Locate(owner));
    }

    /// <summary>Trägt ein Element mit Id in die Symboltabelle ein.</summary>
    internal void Register(Guid id, RefTargetKind kind, string name, XElement where)
    {
        if (id == Guid.Empty) return;
        if (!_symbols.TryAdd(id, (kind, name)))
        {
            Report.Approx(ReportCategory.Verweis, $"Id {id}", "Id mehrfach vergeben; erster Eintrag gilt", Locate(where, name), "source.id.duplicate", name);
        }
    }

    /// <summary>Erzeugt einen Verweis, der im zweiten Durchlauf aufgelöst wird.</summary>
    internal Ref? NewRef(Guid? id, XElement where, string subject)
    {
        if (id is null) return null;
        if (id == Guid.Empty)
        {
            Report.Approx(ReportCategory.Verweis, subject, "Verweis mit leerer Id verworfen", Locate(where), "source.reference.empty");
            return null;
        }
        var r = new Ref { Id = id.Value };
        _pending.Add((r, Locate(where), subject));
        return r;
    }

    /// <summary>Zweiter Durchlauf: alle Verweise auflösen.</summary>
    internal void ResolveReferences()
    {
        foreach (var (r, loc, subject) in _pending)
        {
            Cancellation.ThrowIfCancellationRequested();
            if (_symbols.TryGetValue(r.Id, out var s))
            {
                r.Kind = s.Kind;
                r.Name = s.Name;
            }
            else
            {
                Report.Missing(ReportCategory.Verweis, subject, $"Verweis auf {r.Id} nicht auflösbar (Ziel fehlt in der Datei)", loc, "source.reference.unresolved", r.Id.ToString());
            }
        }
    }

    /// <summary>Art eines registrierten Ziels.</summary>
    internal RefTargetKind KindOf(Guid id) => _symbols.TryGetValue(id, out var s) ? s.Kind : RefTargetKind.Unresolved;

    /// <summary>Berichtet gesammelte angenommene Standardwerte.</summary>
    internal void FlushAssumed()
    {
        foreach (var ((type, prop), (count, loc)) in _assumed.OrderBy(k => k.Key.Type).ThenBy(k => k.Key.Prop))
        {
            var spec = Schema.Find(type, prop)!;
            Report.Approx(ReportCategory.Eigenschaft, $"{type.TrimStart('~')}.{prop}",
                $"fehlt in {count} Element(en); Standardwert {spec.Default} angenommen (nicht belegt)", loc,
                "source.default.assumed", $"{type.TrimStart('~')}.{prop}", count.ToString(System.Globalization.CultureInfo.InvariantCulture), spec.Default ?? "");
        }
        _assumed.Clear();
    }

    /// <summary>Dekodiert einen Textwert (Base64Encoded="true" → UTF-8).</summary>
    internal string DecodeText(XElement e)
    {
        var flag = (string?)e.Attribute("Base64Encoded");
        if (flag is not null && bool.TryParse(flag, out var b) && b)
        {
            try
            {
                return Encoding.UTF8.GetString(Convert.FromBase64String(e.Value.Trim()));
            }
            catch (FormatException)
            {
                Report.Approx(ReportCategory.Eigenschaft, e.Name.LocalName, "Base64-Text ungültig, Rohwert übernommen", Locate(e), "source.base64.invalid", e.Name.LocalName);
                return e.Value;
            }
        }
        return e.Value;
    }

    /// <summary>Dekodiert Base64-Binärdaten mit Größengrenze.</summary>
    internal byte[]? DecodeBinary(XElement e)
    {
        var text = e.Value;
        if (text.Length / 4L * 3 > Limits.MaxEmbeddedBytes)
            throw new ImportAbortException(ImportFailure.LimitExceeded,
                $"Eingebettete Daten zu groß ({Locate(e)}, Grenze {Limits.MaxEmbeddedBytes} Byte).");
        try
        {
            return Convert.FromBase64String(text.Trim());
        }
        catch (FormatException)
        {
            Report.Missing(ReportCategory.Eigenschaft, e.Name.LocalName, "Binärdaten (Base64) ungültig", Locate(e), "source.base64.invalid", e.Name.LocalName);
            return null;
        }
    }

    /// <summary>Namen verschlüsselter oder vertraulicher Elemente, deren Wert nie übernommen wird.</summary>
    internal static readonly HashSet<string> SecretElementNames = new(StringComparer.Ordinal)
    {
        "ConnectionString", "LegacyConnectionString", "Password", "EncryptedData", "LockPassword", "LicenseInfos",
    };

    /// <summary>Unbekanntes Element als Rohdaten (ohne verschlüsselte Inhalte).</summary>
    internal RawElement Raw(XElement e)
    {
        var copy = new XElement(e);
        foreach (var d in copy.DescendantsAndSelf().Where(x => SecretElementNames.Contains(x.Name.LocalName)).ToList())
        {
            d.RemoveNodes();
            d.Add(new XText("[nicht übernommen]"));
        }
        return new RawElement
        {
            Element = e.Name.LocalName,
            Type = (string?)e.Attribute("Type"),
            Location = Locate(e),
            Xml = Scrubber.Scrub(copy.ToString(SaveOptions.DisableFormatting)),
        };
    }

    /// <summary>Generischer Strukturknoten.</summary>
    internal StructureNode Structure(XElement e)
    {
        CountItem();
        var node = new StructureNode { Element = e.Name.LocalName, Type = (string?)e.Attribute("Type") };
        if (SecretElementNames.Contains(node.Element))
        {
            node.Value = "[nicht übernommen]";
            return node;
        }
        if (!e.HasElements)
        {
            var v = DecodeText(e);
            if (node.Element.Contains("Base64", StringComparison.Ordinal) || node.Element.EndsWith("DevModeBuffer", StringComparison.Ordinal) || node.Element == "EmbeddedData")
                v = $"[Binärdaten, {v.Length} Zeichen Base64]";
            else if (v.Length > 65536)
                v = $"[Text, {v.Length} Zeichen]";
            node.Value = v.Length == 0 ? null : Scrubber.Scrub(v);
            return node;
        }
        node.Children = e.Elements().Select(Structure).ToList();
        return node;
    }

    /// <summary>
    /// Strukturknoten eines Formulars bzw. einer Aktion: wie <see cref="Structure"/>, zusätzlich Verweise (Kind <c>Id</c>
    /// mit GUID) für den zweiten Durchlauf und eingebettete Bilder (<c>Base64StringValue</c>, mit Größengrenze).
    /// </summary>
    internal StructureNode FormStructure(XElement e, bool root = true)
    {
        CountItem();
        var node = new StructureNode { Element = e.Name.LocalName, Type = (string?)e.Attribute("Type") };
        if (SecretElementNames.Contains(node.Element))
        {
            node.Value = "[nicht übernommen]";
            return node;
        }
        if (!e.HasElements)
        {
            if (node.Element == "Base64StringValue")
            {
                var data = DecodeBinary(e);
                if (data is { Length: > 0 }) node.Binary = new BinaryBlob(data) { DetectedFormat = FileSignature.Detect(data) };
                node.Value = $"[Binärdaten, {e.Value.Length} Zeichen Base64]";
                return node;
            }
            var v = DecodeText(e);
            if (v.Length > 65536) v = $"[Text, {v.Length} Zeichen]";
            node.Value = v.Length == 0 ? null : Scrubber.Scrub(v);
            return node;
        }
        node.Children = e.Elements().Select(c => FormStructure(c, root: false)).ToList();
        if (!root && e.Elements().Count() <= 2 && Guid.TryParse((string?)e.Element("Id"), out var id) && id != Guid.Empty)
            node.Reference = NewRef(id, e, node.Element);
        return node;
    }
}
