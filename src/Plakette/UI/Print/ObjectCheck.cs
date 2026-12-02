// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;

namespace Plakette.UI.Print;

/// <summary>
/// Prüft Einrichtung und Objekte eines Etiketts mit dem ZPL-Erzeuger – jedes Objekt für sich. So stehen die Fehler
/// aller Objekte in der Liste (der Erzeuger bricht sonst beim ersten ab), und ein Datenfehler in einem Objekt verdeckt
/// keine Fehler der folgenden.
/// </summary>
/// <remarks>
/// Je Objekt bleibt das Ergebnis für seinen letzten Inhalt gemerkt (wie im Erzeuger selbst): Bei einer Eingabe oder
/// beim Blättern werden nur die Objekte neu erzeugt, deren Inhalt sich geändert hat – Bilder und feste Texte nicht.
/// Wer das Etikett ändert, ruft <see cref="Clear"/> auf; die Objekte werden über ihre Referenz erkannt.
/// </remarks>
internal sealed class ObjectCheck
{
    private readonly Dictionary<LabelItem, Entry> _last = new(ReferenceEqualityComparer.Instance);

    private sealed record Entry(string Content, int Dpi, string Culture, DataError[] Errors);

    /// <summary>Zahl der gemerkten Objekte (Tests).</summary>
    internal int CachedCount => _last.Count;

    /// <summary>Wie oft ein Objekt tatsächlich erzeugt wurde (Tests: gemerkte Ergebnisse werden nicht neu erzeugt).</summary>
    internal int WriteCount { get; private set; }

    /// <summary>Vergisst alle gemerkten Ergebnisse (das Etikett hat sich geändert).</summary>
    public void Clear() => _last.Clear();

    /// <summary>
    /// Fehler der Einrichtung und aller Objekte für die Werte <paramref name="values"/>, in Dokumentreihenfolge. Ist die
    /// Einrichtung ungültig, stehen nur deren Fehler im Ergebnis (ohne gültige Einrichtung entsteht kein Objekt).
    /// </summary>
    public List<DataError> Check(LabelDocument document, ResolvedLabel values)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(values);
        var errors = new List<DataError>();
        // Einrichtung: dasselbe Etikett ohne Objekte
        if (!TryWrite(new LabelDocument { Setup = document.Setup }, values, errors)) return errors;

        int dpi = document.Setup.Dpi;
        string culture = CultureInfo.CurrentUICulture.Name;
        var seen = new HashSet<LabelItem>(ReferenceEqualityComparer.Instance);
        foreach (var item in document.Items ?? [])
        {
            if (item is null || !seen.Add(item)) continue;
            string content = LabelRenderer.ResolveContent(item, values, out _);
            if (_last.TryGetValue(item, out var last) && last.Dpi == dpi && last.Culture == culture
                && string.Equals(last.Content, content, StringComparison.Ordinal))
            {
                errors.AddRange(last.Errors);
                continue;
            }
            var found = new List<DataError>();
            WriteCount++;
            TryWrite(ItemSlice.ForItem(document, item), values, found);
            _last[item] = new Entry(content, dpi, culture, [.. found]);
            errors.AddRange(found);
        }
        // Gelöschte Objekte vergessen
        foreach (var gone in _last.Keys.Where(k => !seen.Contains(k)).ToList()) _last.Remove(gone);
        return errors;
    }

    /// <summary>Erzeugt das ZPL von <paramref name="document"/>; false und die Fehler in <paramref name="errors"/>, wenn es scheitert.</summary>
    private static bool TryWrite(LabelDocument document, ResolvedLabel values, List<DataError> errors)
    {
        string? itemId = document.Items.Count > 0 ? document.Items[^1].Id : null;
        try
        {
            ZplWriter.Write(document, values, 1);
            return true;
        }
        catch (ZplException ex)
        {
            errors.AddRange(ex.Errors);
        }
        catch (InsufficientMemoryException ex)
        {
            errors.Add(new DataError(null, itemId, ex.Message));
        }
        catch (OutOfMemoryException)
        {
            errors.Add(new DataError(null, itemId, PrintStrings.Print_Service_OutOfMemory));
        }
        return false;
    }
}
