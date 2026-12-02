// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Xml.Linq;
using Plakette.Import.NiceLabel.Model;
using Plakette.Import.NiceLabel.Reporting;

namespace Plakette.Import.NiceLabel.Xml;

/// <summary>
/// Liest die Kindelemente eines Objekts namensbasiert mit den Standardwerten aus dem
/// <see cref="Schema"/>. Merkt sich, was gelesen wurde; der Rest gilt als unbekannt und wird roh mitgeführt.
/// </summary>
internal sealed class NlReader
{
    private readonly HashSet<string> _consumed = new(StringComparer.Ordinal);

    internal NlReader(ReadContext ctx, XElement element, string type)
    {
        Ctx = ctx;
        Element = element;
        Type = type;
    }

    internal ReadContext Ctx { get; }
    internal XElement Element { get; }

    /// <summary>Klasse im Schema (z. B. <c>TextDocumentItem</c>).</summary>
    internal string Type { get; }

    /// <summary>Wert des Attributs <c>Type</c> bzw. der Ersatzname.</summary>
    internal static string TypeOf(XElement e, string fallback) => (string?)e.Attribute("Type") ?? fallback;

    /// <summary>Ortsangabe des Objekts.</summary>
    internal string Location(string? name = null) => Ctx.Locate(Element, name);

    private PropSpec Spec(string name)
    {
        var spec = Schema.Find(Type, name)
            ?? throw new InvalidOperationException($"Eigenschaft {Type}.{name} fehlt im Schema");
        ReadContext.LookedUp.TryAdd((spec.Type, spec.Name), 0);
        return spec;
    }

    /// <summary>Kindelement holen und als gelesen markieren.</summary>
    internal XElement? Child(string name)
    {
        Spec(name);
        _consumed.Add(name);
        return Element.Element(name);
    }

    /// <summary>True, wenn das Kindelement vorhanden ist.</summary>
    internal bool Has(string name) => Child(name) is not null;

    private string? Raw(string name, out PropSpec spec, out bool present)
    {
        spec = Spec(name);
        _consumed.Add(name);
        var e = Element.Element(name);
        present = e is not null;
        if (e is not null) return Ctx.DecodeText(e);
        if (spec.Flags.HasFlag(PropFlags.Assumed) && !_noAssume) Ctx.NoteAssumed(spec, Element);
        return spec.Default;
    }

    private bool _noAssume;

    /// <summary>Ganzzahl ohne Meldung eines angenommenen Standards (Feld ist im Kontext bedeutungslos).</summary>
    internal int? IntOrNullNoAssume(string name)
    {
        _noAssume = true;
        try { return IntOrNull(name); } finally { _noAssume = false; }
    }

    /// <summary>Aufzählung ohne Meldung eines angenommenen Standards (Feld ist im Kontext bedeutungslos).</summary>
    internal T EnumNoAssume<T>(string name) where T : struct, Enum
    {
        _noAssume = true;
        try { return Enum<T>(name); } finally { _noAssume = false; }
    }

    /// <summary>Wahrheitswert ohne Meldung eines angenommenen Standards.</summary>
    internal bool BoolNoAssume(string name)
    {
        _noAssume = true;
        try { return Bool(name); } finally { _noAssume = false; }
    }

    /// <summary>Kommazahl ohne Meldung eines angenommenen Standards.</summary>
    internal double DblNoAssume(string name)
    {
        _noAssume = true;
        try { return Dbl(name); } finally { _noAssume = false; }
    }

    /// <summary>Farbe ohne Meldung eines angenommenen Standards.</summary>
    internal string ColorNoAssume(string name)
    {
        _noAssume = true;
        try { return Color(name); } finally { _noAssume = false; }
    }

    private void Invalid(string name, string? value, string expected, PropSpec spec)
        => Ctx.Report.Approx(ReportCategory.Eigenschaft, $"{Type.TrimStart('~')}.{name}",
            $"Wert „{Trunc(value)}“ ist kein gültiger {expected}; Standardwert {spec.Default ?? "(keiner)"} verwendet",
            Ctx.Locate(Element.Element(name) ?? Element), "source.value.invalid", $"{Type.TrimStart('~')}.{name}", spec.Default ?? "");

    private static string Trunc(string? v) => v is null ? "" : v.Length > 40 ? v[..40] + "…" : v;

    /// <summary>Text (null, wenn weder vorhanden noch Standard).</summary>
    internal string? Str(string name) => Raw(name, out _, out _);

    /// <summary>Text, nie null.</summary>
    internal string StrOrEmpty(string name) => Str(name) ?? "";

    /// <summary>Wahrheitswert (True/False, auch 0/1).</summary>
    internal bool Bool(string name)
    {
        var v = Raw(name, out var spec, out var present);
        if (TryBool(v, out var b)) return b;
        if (present) Invalid(name, v, "Wahrheitswert", spec);
        TryBool(spec.Default, out b);
        return b;
    }

    /// <summary>Wahrheitswert oder null, wenn weder vorhanden noch Standard.</summary>
    internal bool? BoolOrNull(string name)
    {
        var v = Raw(name, out var spec, out var present);
        if (v is null) return null;
        if (TryBool(v, out var b)) return b;
        if (present) Invalid(name, v, "Wahrheitswert", spec);
        return TryBool(spec.Default, out b) ? b : null;
    }

    private static bool TryBool(string? v, out bool b)
    {
        b = false;
        if (v is null) return false;
        if (bool.TryParse(v.Trim(), out b)) return true;
        if (int.TryParse(v.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) { b = i != 0; return true; }
        return false;
    }

    /// <summary>Ganzzahl.</summary>
    internal int Int(string name) => IntOrNull(name) ?? 0;

    /// <summary>Ganzzahl oder null.</summary>
    internal int? IntOrNull(string name)
    {
        var v = Raw(name, out var spec, out var present);
        if (v is null) return null;
        if (int.TryParse(v.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return i;
        if (double.TryParse(v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d == Math.Floor(d) && Math.Abs(d) < int.MaxValue)
            return (int)d;
        if (present) Invalid(name, v, "Ganzzahlwert", spec);
        return spec.Default is null ? null : int.Parse(spec.Default, CultureInfo.InvariantCulture);
    }

    /// <summary>Kommazahl (invariant).</summary>
    internal double Dbl(string name) => DblOrNull(name) ?? 0;

    /// <summary>Kommazahl oder null.</summary>
    internal double? DblOrNull(string name)
    {
        var v = Raw(name, out var spec, out var present);
        if (v is null) return null;
        if (double.TryParse(v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            && (double.IsFinite(d) || v.Trim() == "NaN")) return d;
        if (present) Invalid(name, v, "Zahlenwert", spec);
        return spec.Default is null ? null : double.Parse(spec.Default, CultureInfo.InvariantCulture);
    }

    /// <summary>GUID oder null.</summary>
    internal Guid? GuidOrNull(string name)
    {
        var v = Raw(name, out var spec, out var present);
        if (v is null) return null;
        if (Guid.TryParse(v.Trim(), out var g)) return g;
        if (present) Invalid(name, v, "GUID-Wert", spec);
        return null;
    }

    /// <summary>Farbe AARRGGBB.</summary>
    internal string Color(string name)
    {
        var v = Raw(name, out var spec, out var present);
        if (v is not null && v.Trim().Length == 8 && uint.TryParse(v.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
            return v.Trim().ToUpperInvariant();
        if (present) Invalid(name, v, "Farbwert (AARRGGBB)", spec);
        return spec.Default ?? "FF000000";
    }

    /// <summary>OLE-Automation-Datum, lokale Zeit.</summary>
    internal DateTime? OaDate(string name, out double? raw)
    {
        raw = DblOrNull(name);
        if (raw is null) return null;
        try
        {
            return DateTime.FromOADate(raw.Value);
        }
        catch (ArgumentException)
        {
            Ctx.Report.Approx(ReportCategory.Eigenschaft, $"{Type}.{name}", "OLE-Datum außerhalb des gültigen Bereichs", Location(), "source.date.invalid", $"{Type}.{name}");
            return null;
        }
    }

    /// <summary>Aufzählung: Zahl oder Name (Konverter „o“).</summary>
    internal T Enum<T>(string name) where T : struct, Enum
    {
        var v = Raw(name, out var spec, out var present);
        if (TryEnum<T>(v, out var r, out var known))
        {
            if (!known && present)
                Ctx.Report.Approx(ReportCategory.Eigenschaft, $"{Type.TrimStart('~')}.{name}",
                    $"unbekannter Aufzählungswert {v} übernommen", Ctx.Locate(Element.Element(name) ?? Element),
                    "source.enum.unknown", $"{Type.TrimStart('~')}.{name}", v ?? "");
            return r;
        }
        if (present) Invalid(name, v, "Aufzählungswert", spec);
        TryEnum<T>(spec.Default, out r, out _);
        return r;
    }

    /// <summary>Aufzählung oder null.</summary>
    internal T? EnumOrNull<T>(string name) where T : struct, Enum
    {
        var e = Element.Element(name);
        var spec = Schema.Find(Type, name);
        if (e is null && spec?.Default is null) { Child(name); return null; }
        return Enum<T>(name);
    }

    private static bool TryEnum<T>(string? v, out T value, out bool known) where T : struct, Enum
    {
        value = default;
        known = false;
        if (v is null) return false;
        v = v.Trim();
        if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i))
        {
            value = (T)System.Enum.ToObject(typeof(T), i);
            known = IsKnown(value, i);
            return true;
        }
        if (System.Enum.TryParse(v, ignoreCase: true, out value))
        {
            known = true;
            return true;
        }
        return false;
    }

    private static bool IsKnown<T>(T value, int raw) where T : struct, Enum
    {
        if (System.Enum.IsDefined(value)) return true;
        if (typeof(T).IsDefined(typeof(FlagsAttribute), false))
        {
            var all = System.Enum.GetValues<T>().Aggregate(0, (acc, x) => acc | Convert.ToInt32(x, CultureInfo.InvariantCulture));
            return (raw & ~all) == 0;
        }
        return false;
    }

    /// <summary>Binärdaten (Base64) mit Formaterkennung.</summary>
    internal BinaryBlob? Bytes(string name)
    {
        var e = Child(name);
        if (e is null) return null;
        var data = Ctx.DecodeBinary(e);
        return data is null || data.Length == 0 ? null : new BinaryBlob(data) { DetectedFormat = FileSignature.Detect(data) };
    }

    /// <summary>Unterobjekt; Klasse aus <c>Type</c> oder Ersatzname.</summary>
    internal NlReader? Obj(string name, string fallbackType)
    {
        var e = Child(name);
        if (e is null) return null;
        var t = TypeOf(e, fallbackType);
        return new NlReader(Ctx, e, Schema.HasType(t) ? t : fallbackType);
    }

    /// <summary>Elemente einer Liste (beliebiger Elementname je Eintrag).</summary>
    internal IReadOnlyList<XElement> List(string name)
    {
        var e = Child(name);
        return e is null ? [] : e.Elements().ToList();
    }

    /// <summary>Verweis aus Unterelement mit <c>Id</c>.</summary>
    internal Ref? Ref(string name, string subject)
    {
        var e = Child(name);
        return e is null ? null : RefFrom(Ctx, e, subject);
    }

    /// <summary>Verweis aus einem Element <c>&lt;X Type="…Reference"&gt;&lt;Id&gt;…&lt;/Id&gt;&lt;/X&gt;</c>.</summary>
    internal static Ref? RefFrom(ReadContext ctx, XElement e, string subject)
    {
        var r = new NlReader(ctx, e, "~Reference");
        var id = r.GuidOrNull("Id");
        r.Finish(null, subject);
        return ctx.NewRef(id, e, subject);
    }

    /// <summary>Verweis aus einem GUID-Wertelement (z. B. <c>HorizontalRelativeItem</c>).</summary>
    internal Ref? GuidRef(string name, string subject)
    {
        var id = GuidOrNull(name);
        return id is null ? null : Ctx.NewRef(id, Element.Element(name)!, subject);
    }

    /// <summary>Alle noch nicht gelesenen Kindelemente; werden als gelesen markiert (für generische Übernahme).</summary>
    internal IReadOnlyList<XElement> TakeRemaining()
    {
        var rest = Element.Elements().Where(c => !_consumed.Contains(c.Name.LocalName)).ToList();
        foreach (var c in rest)
        {
            var spec = Schema.Find(Type, c.Name.LocalName);
            if (spec is not null && (spec.Flags & (PropFlags.Ignored | PropFlags.Encrypted | PropFlags.Sensitive)) != 0) continue;
            _consumed.Add(c.Name.LocalName);
        }
        return rest.Where(c => _consumed.Contains(c.Name.LocalName)).ToList();
    }

    /// <summary>Markiert Elemente als bewusst gelesen, ohne sie auszuwerten.</summary>
    internal void Consume(params string[] names)
    {
        foreach (var n in names) Child(n);
    }

    /// <summary>
    /// Abschluss: nicht gelesene Kindelemente melden. Verschlüsselte Felder als „nicht übernommen“,
    /// bewusst ignorierte still, alles andere roh in <paramref name="sink"/>.
    /// </summary>
    internal List<RawElement>? Finish(List<RawElement>? sink, string subject)
    {
        foreach (var child in Element.Elements())
        {
            var n = child.Name.LocalName;
            if (_consumed.Contains(n)) continue;
            var spec = Schema.Find(Type, n);
            if (spec is not null)
            {
                ReadContext.LookedUp.TryAdd((spec.Type, spec.Name), 0);
                if (spec.Flags.HasFlag(PropFlags.Encrypted))
                {
                    Ctx.Report.Missing(ReportCategory.Sicherheit, $"{subject}: {n}",
                        "verschlüsseltes Feld, wird bewusst nicht entschlüsselt", Ctx.Locate(child), "source.encrypted", n);
                    continue;
                }
                if (spec.Flags.HasFlag(PropFlags.Ignored) || spec.Flags.HasFlag(PropFlags.Sensitive)) continue;
            }
            sink ??= [];
            sink.Add(Ctx.Raw(child));
            Ctx.Report.Missing(ReportCategory.Eigenschaft, $"{subject}: {n}",
                spec is null ? "unbekanntes Element, roh mitgeführt" : "bekanntes Element ohne Auswertung, roh mitgeführt",
                Ctx.Locate(child), spec is null ? "source.element.unknown" : "source.element.raw", n);
        }
        return sink;
    }
}
