// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Reflection;
using System.Text.Json.Serialization;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Settings.Policies;

/// <summary>Eine Funktion, die sich per Richtlinie abschalten lässt.</summary>
/// <param name="Id">Feste Kennung, z. B. „object.rfid“, „function.formula“, „database.odbc“, „print.store“.</param>
/// <param name="Group">Bereich: „object“, „variable“, „function“, „database“, „print“.</param>
public sealed record FeatureSwitch(string Id, string Group);

/// <summary>
/// Funktionsschalter in einer Tabelle statt Editionen (Kapitel 14 DA-705, SE-099, NL-001 ff.): Plakette hat keine Editionen
/// und keine Lizenzprüfung, aber ein Administrator kann einzelne Objektarten, Datenquellen und Druckfunktionen abschalten
/// (Einstellung bzw. Richtlinie <see cref="PlaketteSettings.DisabledFeatures"/>). Eine abgeschaltete Objektart oder
/// Datenquelle lässt sich weder anlegen noch öffnen; abgeschaltete Druckfunktionen fragt ihr Baustein über
/// <see cref="IsEnabled"/> ab.
/// </summary>
public static class FeatureSwitches
{
    /// <summary>Speichern von Etiketten und Schriften im Drucker (Store/Recall, B10).</summary>
    public const string PrintStore = "print.store";
    /// <summary>Eigene ZPL-Befehle (vor/nach dem Etikett, je Feld, B10).</summary>
    public const string PrintCustomZpl = "print.customZpl";
    /// <summary>Druck in eine Datei.</summary>
    public const string PrintToFile = "print.file";
    /// <summary>Druck über das Netzwerk (TCP).</summary>
    public const string PrintNetwork = "print.network";

    /// <summary>Alle Schalter: je Objektart, Variablenart, Funktionsart und Datenbankart einer, dazu die Druckfunktionen.</summary>
    public static IReadOnlyList<FeatureSwitch> All { get; } = Build();

    /// <summary>Ist die Funktion erlaubt? Unbekannte Kennungen gelten als erlaubt.</summary>
    public static bool IsEnabled(PlaketteSettings settings, string id)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return !settings.DisabledFeatures.Contains(id, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Darf im Drucker gespeichert werden (Store/Recall, Schriften laden – B10/B17)? Nur, wenn weder die Einstellung bzw.
    /// Richtlinie <see cref="PlaketteSettings.AllowStoreInPrinter"/> (<c>devices.allowStore</c>) noch der Schalter
    /// <see cref="PrintStore"/> es verbietet.
    /// </summary>
    public static bool StoreAllowed(PlaketteSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.AllowStoreInPrinter && IsEnabled(settings, PrintStore);
    }

    /// <summary>Kennung der Objektart (Typname im Dateiformat).</summary>
    public static string ForItem(LabelItem item) => "object." + Discriminator(item.GetType(), typeof(LabelItem));

    /// <summary>Kennung der Variablenart.</summary>
    public static string ForVariable(Variable variable) => "variable." + Discriminator(variable.GetType(), typeof(Variable));

    /// <summary>Kennung der Funktionsart.</summary>
    public static string ForFunction(DataFunction function) => "function." + Discriminator(function.GetType(), typeof(DataFunction));

    /// <summary>Kennung der Datenbankart.</summary>
    public static string ForDatabase(DatabaseKind kind) => "database." + JsonNamingPolicy(kind.ToString());

    /// <summary>Anzeigename eines Schalters in der Sprache der Oberfläche.</summary>
    public static string DisplayName(string id)
    {
        var group = id.Split('.')[0];
        var name = id[(group.Length + 1)..];
        var groupName = OptionsStrings.ResourceManager.GetString("Options_Feature_Group_" + group, OptionsStrings.Culture) ?? group;
        return string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Feature_Name, groupName, name);
    }

    /// <summary>
    /// Die abgeschalteten Funktionen, die <paramref name="document"/> verwendet (Objekte aller Etiketten und Seiten samt
    /// Gruppen, Variablen, Funktionen, Datenbanken, Variablen der Solution) – leer, wenn alles erlaubt ist.
    /// </summary>
    public static IReadOnlyList<string> UsedDisabled(LabelDocument document, PlaketteSettings settings)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.DisabledFeatures.Count == 0) return [];
        var used = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var location in ItemTree.All(document)) used.Add(ForItem(location.Item));
        foreach (var label in document.Labels ?? [])
        {
            if (label is null) continue;
            foreach (var variable in label.Variables ?? []) if (variable is not null) used.Add(ForVariable(variable));
            foreach (var function in label.Functions ?? []) if (function is not null) used.Add(ForFunction(function));
            foreach (var database in label.Databases ?? []) if (database is not null) used.Add(ForDatabase(database.Kind));
            if (label.Setup?.ZplBefore is not null || label.Setup?.ZplAfter is not null) used.Add(PrintCustomZpl);
        }
        foreach (var variable in document.SolutionVariables ?? []) if (variable is not null) used.Add(ForVariable(variable));
        // B10: eigene ZPL auch je Feld und je Variable; Store/Recall aus dem Etikett
        if (Printing.Jobs.JobPreparation.UsesCustomCode(document)) used.Add(PrintCustomZpl);
        if ((document.Labels ?? []).Any(l => l?.Setup?.Print?.Recall is not null)) used.Add(PrintStore);
        return used.Where(id => !IsEnabled(settings, id)).ToArray();
    }

    private static string Discriminator(Type type, Type baseType) =>
        baseType.GetCustomAttributes<JsonDerivedTypeAttribute>().FirstOrDefault(a => a.DerivedType == type)?.TypeDiscriminator as string
        ?? JsonNamingPolicy(type.Name);

    private static string JsonNamingPolicy(string name) => System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(name);

    private static FeatureSwitch[] Build()
    {
        var list = new List<FeatureSwitch>();
        void AddDerived(Type baseType, string group)
        {
            foreach (var attribute in baseType.GetCustomAttributes<JsonDerivedTypeAttribute>())
                if (attribute.TypeDiscriminator is string name) list.Add(new FeatureSwitch(group + "." + name, group));
        }
        AddDerived(typeof(LabelItem), "object");
        AddDerived(typeof(Variable), "variable");
        AddDerived(typeof(DataFunction), "function");
        foreach (var kind in Enum.GetValues<DatabaseKind>()) list.Add(new FeatureSwitch(ForDatabase(kind), "database"));
        foreach (var id in new[] { PrintStore, PrintCustomZpl, PrintToFile, PrintNetwork }) list.Add(new FeatureSwitch(id, "print"));
        return list.ToArray();
    }
}
