// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

// Datenquellen im Designer (B8): Funktionen wählen, anlegen, löschen, umbenennen, kopieren, einfügen, importieren
internal sealed partial class DesignerSession
{
    private int _functionIndex = -1;

    /// <summary>Die Funktionen des Etiketts.</summary>
    public List<DataFunction> Functions => CurrentLabel.Functions;

    /// <summary>Die gewählte Funktion (dann ist weder Objekt noch Variable gewählt), sonst null.</summary>
    public DataFunction? SelectedFunction => _functionIndex >= 0 && _functionIndex < Functions.Count ? Functions[_functionIndex] : null;

    /// <summary>Die gewählte Datenquelle (Variable oder Funktion); null = keine.</summary>
    public object? SelectedSource => (object?)SelectedVariable ?? SelectedFunction;

    /// <summary>Wählt eine Funktion zum Bearbeiten; null = keine.</summary>
    public void SelectFunction(DataFunction? function)
    {
        int index = function is null ? -1 : Functions.IndexOf(function);
        if (index == _functionIndex && (index < 0 || (_selection.Count == 0 && _variableIndex < 0))) return;
        _functionIndex = index;
        if (index >= 0)
        {
            _selection.Clear();
            _variableIndex = -1;
        }
        History.EndMerge();
        SelectionChanged?.Invoke();
    }

    /// <summary>Gibt es den Namen bei einer Funktion oder Datenbank (außer <paramref name="except"/>)?</summary>
    private bool OtherSourceNamed(string name, object? except) =>
        Functions.Any(f => !ReferenceEquals(f, except) && string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))
        || CurrentLabel.Databases.Any(d => !ReferenceEquals(d, except) && string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Gibt es den Namen im Namensraum (außer bei <paramref name="except"/>)?</summary>
    public bool SourceNameTaken(string name, object? except) =>
        Variables.Any(v => !ReferenceEquals(v, except) && string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase)) || OtherSourceNamed(name, except);

    /// <summary>Ein freier Name aus dem Grundnamen und einer Nummer.</summary>
    private string FreeSourceName(string baseName)
    {
        if (!Variable.IsValidName(baseName + "1")) baseName = "Var";
        for (int n = 1; ; n++)
        {
            var name = baseName + n.ToString(CultureInfo.InvariantCulture);
            if (!SourceNameTaken(name, null)) return name;
        }
    }

    /// <summary>Legt eine Variable beliebiger Art mit freiem Namen an und wählt sie.</summary>
    public Variable AddSource(Variable variable, string baseName)
    {
        variable.Name = FreeSourceName(baseName);
        Edit(d => d.Variables.Add(variable));
        SelectVariable(variable);
        return variable;
    }

    /// <summary>Legt eine Funktion mit freiem Namen an und wählt sie.</summary>
    public DataFunction AddFunction(DataFunction function, string baseName)
    {
        function.Name = FreeSourceName(baseName);
        Edit(d => d.PrimaryLabel.Functions.Add(function));
        SelectFunction(function);
        return function;
    }

    /// <summary>Löscht eine Funktion (Platzhalter darauf werden zu Fehlern am Objekt).</summary>
    public bool DeleteFunction(DataFunction function)
    {
        bool changed = Edit(d => d.PrimaryLabel.Functions.Remove(function));
        _functionIndex = -1;
        SelectionChanged?.Invoke();
        return changed;
    }

    /// <summary>Prüft einen Namen für eine Datenquelle; null = gültig, sonst die Meldung.</summary>
    public string? CheckSourceName(string name, object? except)
    {
        if (!Variable.IsValidName(name)) return DesignerStrings.Designer_Error_NameInvalid;
        if (SourceNameTaken(name, except)) return string.Format(CultureInfo.CurrentCulture, DesignerStrings.Designer_Error_NameTaken, name);
        return null;
    }

    /// <summary>Benennt eine Funktion um (in einer laufenden Änderung) und passt alle Verweise an; null oder Meldung.</summary>
    public string? RenameFunctionInEdit(DataFunction function, string name)
    {
        name = (name ?? "").Trim();
        if (CheckSourceName(name, function) is { } error) return error;
        var old = function.Name;
        if (old == name) return null;
        function.Name = name;
        RenameReferencesInEdit(old, name, function);
        return null;
    }

    /// <summary>Alle Verweise im Etikett von <paramref name="oldName"/> auf <paramref name="newName"/> (Inhalte, Eingänge, Formeln, Namensfelder).</summary>
    private void RenameReferencesInEdit(string oldName, string newName, object? keep = null) =>
        DataSourceTransfer.RenameReferences(CurrentLabel, oldName, newName);

    /// <summary>Die gewählte Datenquelle als Text für die Zwischenablage; null ohne Auswahl.</summary>
    public string? CopySource() => SelectedSource switch
    {
        Variable v => DataSourceTransfer.Export([v], []),
        DataFunction f => DataSourceTransfer.Export([], [f]),
        _ => null,
    };

    /// <summary>Fügt Datenquellen ein (Zwischenablage, Import); doppelte Namen bekommen eine Nummer. Liefert die Zahl.</summary>
    public int InsertSources(DataSourceSet set)
    {
        IReadOnlyList<string> names = [];
        Edit(d => names = DataSourceTransfer.Merge(d.PrimaryLabel, set));
        if (names.Count > 0)
        {
            var last = names[^1];
            if (Variables.FirstOrDefault(v => v.Name == last) is { } variable) SelectVariable(variable);
            else SelectFunction(Functions.FirstOrDefault(f => f.Name == last));
        }
        return names.Count;
    }

    /// <summary>Löscht die gewählte Datenquelle.</summary>
    public bool DeleteSelectedSource() => SelectedSource switch
    {
        Variable v => DeleteVariable(v),
        DataFunction f => DeleteFunction(f),
        _ => false,
    };

    /// <summary>Setzt die Abfragereihenfolge: die Eingaben in dieser Reihenfolge bekommen 1, 2, 3 …</summary>
    public void SetPromptOrder(IReadOnlyList<PromptVariable> order) => Edit(_ =>
    {
        for (int i = 0; i < order.Count; i++) order[i].PromptOrder = i + 1;
    });
}
