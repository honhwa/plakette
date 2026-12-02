// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.Core.Catalog;

/// <summary>Ergebnis eines Imports in die eigenen Einträge.</summary>
/// <param name="Added">Neu aufgenommen.</param>
/// <param name="Replaced">Vorhandene Einträge mit derselben Kennung ersetzt.</param>
/// <param name="Skipped">Übergangen (ungültig oder schon vorhanden ohne Ersetzen).</param>
/// <param name="Problems">Hinweise (übersetzt).</param>
public sealed record StockImportResult(int Added, int Replaced, int Skipped, IReadOnlyList<string> Problems);

/// <summary>
/// Der Etikettenkatalog (E7): die eingebauten, generischen Einträge, der Firmenkatalog (Richtlinie <c>catalog.company</c>,
/// nur lesen) und die eigenen Einträge des Benutzers (offene JSON-Datei, bearbeitbar), mit Suche, Import und Export.
/// Gleiche Kennungen: eigene vor Firma vor eingebaut.
/// </summary>
public sealed class StockCatalog
{
    /// <summary>Name der Datei der eigenen Einträge im Datenordner des Benutzers.</summary>
    public const string UserFileName = "etikettenkatalog.json";

    private static readonly Lazy<IReadOnlyList<LabelStock>> s_builtIn = new(LoadBuiltIn);
    private readonly List<LabelStock> _user;
    private readonly List<LabelStock> _company;
    private readonly List<string> _problems = [];

    private StockCatalog(string? userPath, string? companyPath, List<LabelStock> user, List<LabelStock> company, string? companyName)
    {
        UserPath = userPath;
        CompanyPath = companyPath;
        _user = user;
        _company = company;
        CompanyName = companyName;
    }

    /// <summary>Die eingebauten Einträge (aus dem Programm, unveränderlich).</summary>
    public static IReadOnlyList<LabelStock> BuiltIn => s_builtIn.Value;

    /// <summary>Nur die eingebauten Einträge (Tests, Befehlszeile ohne Einstellungen).</summary>
    public static StockCatalog BuiltInOnly() => new(null, null, [], [], null);

    /// <summary>Standardpfad der eigenen Einträge.</summary>
    public static string DefaultUserPath => Path.Combine(AppPaths.DataDirectory, UserFileName);

    /// <summary>Datei der eigenen Einträge; null = keine (dann lässt sich nichts speichern).</summary>
    public string? UserPath { get; }

    /// <summary>Datei des Firmenkatalogs; null = keiner.</summary>
    public string? CompanyPath { get; }

    /// <summary>Name des Firmenkatalogs (aus der Datei); null = keiner.</summary>
    public string? CompanyName { get; }

    /// <summary>Hinweise beim Laden (übersetzt): nicht lesbare Dateien, übergangene Einträge.</summary>
    public IReadOnlyList<string> Problems => _problems;

    /// <summary>Die eigenen Einträge.</summary>
    public IReadOnlyList<LabelStock> UserEntries => _user;

    /// <summary>Die Einträge des Firmenkatalogs.</summary>
    public IReadOnlyList<LabelStock> CompanyEntries => _company;

    /// <summary>Alle Einträge: eigene, Firma, eingebaut (ohne verdeckte gleiche Kennungen).</summary>
    public IReadOnlyList<LabelStock> Entries
    {
        get
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<LabelStock>();
            foreach (var stock in _user.Concat(_company).Concat(BuiltIn))
                if (seen.Add(stock.Id)) result.Add(stock);
            return result;
        }
    }

    /// <summary>
    /// Lädt den Katalog: eigene Einträge aus <paramref name="userPath"/> (fehlt die Datei, ist die Liste leer), den
    /// Firmenkatalog aus <paramref name="companyPath"/> (null/leer = keiner). Wirft nie; Probleme stehen in <see cref="Problems"/>.
    /// </summary>
    public static StockCatalog Load(string? userPath, string? companyPath)
    {
        var problems = new List<string>();
        var user = new List<LabelStock>();
        var company = new List<LabelStock>();
        string? companyName = null;
        userPath = string.IsNullOrWhiteSpace(userPath) ? null : userPath.Trim();
        companyPath = string.IsNullOrWhiteSpace(companyPath) ? null : companyPath.Trim();
        if (userPath is not null && File.Exists(userPath))
        {
            try
            {
                user = StockCatalogFile.Read(userPath, problems).Stocks;
            }
            catch (StockCatalogException ex)
            {
                problems.Add(ex.Message);
            }
        }
        if (companyPath is not null)
        {
            try
            {
                var document = StockCatalogFile.Read(companyPath, problems);
                company = document.Stocks;
                companyName = string.IsNullOrWhiteSpace(document.Name) ? null : document.Name.Trim();
            }
            catch (StockCatalogException ex)
            {
                problems.Add(ex.Message);
            }
        }
        foreach (var stock in user) stock.Source = StockSource.User;
        foreach (var stock in company) stock.Source = StockSource.Company;
        var catalog = new StockCatalog(userPath, companyPath, user, company, companyName);
        catalog._problems.AddRange(problems);
        return catalog;
    }

    /// <summary>Der Eintrag mit der Kennung (eigene vor Firma vor eingebaut); null, wenn es ihn nicht gibt.</summary>
    public LabelStock? Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        id = id.Trim();
        return _user.FirstOrDefault(s => Same(s.Id, id)) ?? _company.FirstOrDefault(s => Same(s.Id, id)) ?? BuiltIn.FirstOrDefault(s => Same(s.Id, id));
    }

    /// <summary>
    /// Sucht in Name, Maßen, Familie, Hersteller, Artikelnummer, Titel, Beschreibung und Merkmalen (alle Wörter müssen
    /// vorkommen, ohne Groß-/Kleinschreibung); leerer Text = alle.
    /// </summary>
    public IReadOnlyList<LabelStock> Search(string? text, StockSource? source = null)
    {
        var entries = Entries.Where(s => source is null || s.Source == source);
        var words = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return entries.ToList();
        return entries.Where(s =>
        {
            var haystack = SearchText(s);
            return words.All(w => haystack.Contains(w, StringComparison.CurrentCultureIgnoreCase));
        }).ToList();
    }

    private static string SearchText(LabelStock stock)
    {
        var culture = CultureInfo.CurrentCulture;
        var sb = new StringBuilder();
        sb.Append(stock.DisplayName).Append(' ').Append(stock.SizeText(culture)).Append(' ')
            .Append(StockNames.Family(stock.Family)).Append(' ').Append(stock.Family).Append(' ')
            .Append(stock.Manufacturer).Append(' ').Append(stock.PartNumber).Append(' ').Append(stock.Title).Append(' ')
            .Append(stock.Description).Append(' ').Append(stock.Id);
        foreach (var flag in stock.Flags ?? []) sb.Append(' ').Append(StockNames.Flag(flag));
        // Maße auch als „100x50“ und in mm
        sb.Append(' ').Append(Number(stock.WidthMm)).Append('x').Append(Number(stock.HeightMm));
        return sb.ToString();
    }

    private static string Number(double value) => Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);

    // ================= Eigene Einträge =================

    /// <summary>Kann der Benutzer eigene Einträge speichern?</summary>
    public bool CanEdit => UserPath is not null;

    /// <summary>
    /// Nimmt einen eigenen Eintrag auf bzw. ersetzt den mit derselben Kennung und speichert die Datei. Ohne Kennung
    /// bekommt er eine neue. Name eindeutig je Hersteller und Familie (OB-152).
    /// </summary>
    /// <exception cref="StockCatalogException">Ungültig, Name doppelt oder die Datei nicht schreibbar.</exception>
    public LabelStock Save(LabelStock stock)
    {
        ArgumentNullException.ThrowIfNull(stock);
        if (UserPath is null) throw new StockCatalogException(CatalogStrings.Catalog_Error_NoUserFile);
        var copy = stock.Clone();
        copy.Source = StockSource.User;
        if (string.IsNullOrWhiteSpace(copy.Id)) copy.Id = NewId(copy);
        StockCatalogFile.Normalize(copy);
        if (StockCatalogFile.Problem(copy) is { } problem) throw new StockCatalogException(problem);
        if (NameConflict(copy) is { } other)
            throw new StockCatalogException(string.Format(CultureInfo.CurrentCulture, CatalogStrings.Catalog_Error_NameTaken, copy.DisplayName, other.Id));
        var list = new List<LabelStock>(_user);
        int index = list.FindIndex(s => Same(s.Id, copy.Id));
        if (index >= 0) list[index] = copy;
        else list.Add(copy);
        Persist(list);
        return copy;
    }

    /// <summary>Entfernt einen eigenen Eintrag und speichert; false, wenn es ihn nicht gibt.</summary>
    /// <exception cref="StockCatalogException">Die Datei ist nicht schreibbar.</exception>
    public bool Remove(string id)
    {
        if (UserPath is null) return false;
        var list = new List<LabelStock>(_user);
        if (list.RemoveAll(s => Same(s.Id, id)) == 0) return false;
        Persist(list);
        return true;
    }

    /// <summary>Der eigene Eintrag mit gleichem Namen, Hersteller und gleicher Familie (eine andere Kennung), sonst null.</summary>
    public LabelStock? NameConflict(LabelStock stock)
    {
        ArgumentNullException.ThrowIfNull(stock);
        return _user.FirstOrDefault(s => !Same(s.Id, stock.Id) && Same(s.DisplayName, stock.DisplayName)
                                         && Same(s.Family, stock.Family) && Same(s.Manufacturer, stock.Manufacturer));
    }

    /// <summary>Eine neue, freie Kennung aus dem Namen bzw. den Maßen („eigen.100x50“, „eigen.100x50-2“ …).</summary>
    public string NewId(LabelStock stock)
    {
        ArgumentNullException.ThrowIfNull(stock);
        var basis = "user." + Slug(string.IsNullOrWhiteSpace(stock.Name) ? Number(stock.WidthMm) + "x" + Number(stock.HeightMm) : stock.Name);
        var id = basis;
        for (int n = 2; Find(id) is not null; n++) id = basis + "-" + n.ToString(CultureInfo.InvariantCulture);
        return id;
    }

    private static string Slug(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in text.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c) || c is '.' or '_') sb.Append(c);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
            if (sb.Length >= 48) break;
        }
        var slug = sb.ToString().Trim('-');
        return slug.Length == 0 ? "stock" : slug;
    }

    private void Persist(List<LabelStock> list)
    {
        var document = new StockCatalogDocument { Stocks = list };
        StockCatalogFile.Write(UserPath!, document);
        _user.Clear();
        _user.AddRange(list);
    }

    // ================= Import und Export =================

    /// <summary>
    /// Übernimmt die Einträge einer Katalogdatei in die eigenen (OB-156, DF-056). Gleiche Kennung: ersetzen, wenn
    /// <paramref name="replace"/>, sonst übergehen; gleicher Name in derselben Familie: übergehen.
    /// </summary>
    /// <exception cref="StockCatalogException">Datei nicht lesbar oder eigene Datei nicht schreibbar.</exception>
    public StockImportResult Import(string path, bool replace)
    {
        if (UserPath is null) throw new StockCatalogException(CatalogStrings.Catalog_Error_NoUserFile);
        var problems = new List<string>();
        var incoming = StockCatalogFile.Read(path, problems).Stocks;
        var list = new List<LabelStock>(_user);
        int added = 0, replaced = 0, skipped = problems.Count;
        foreach (var stock in incoming)
        {
            stock.Source = StockSource.User;
            int index = list.FindIndex(s => Same(s.Id, stock.Id));
            if (index >= 0)
            {
                if (!replace)
                {
                    skipped++;
                    problems.Add(string.Format(CultureInfo.CurrentCulture, CatalogStrings.Catalog_Import_Exists, stock.Id));
                    continue;
                }
                list[index] = stock;
                replaced++;
                continue;
            }
            if (list.Any(s => Same(s.DisplayName, stock.DisplayName) && Same(s.Family, stock.Family) && Same(s.Manufacturer, stock.Manufacturer)))
            {
                skipped++;
                problems.Add(string.Format(CultureInfo.CurrentCulture, CatalogStrings.Catalog_Error_NameTaken, stock.DisplayName, stock.Id));
                continue;
            }
            list.Add(stock);
            added++;
        }
        if (added + replaced > 0) Persist(list);
        return new StockImportResult(added, replaced, skipped, problems);
    }

    /// <summary>Schreibt Einträge als Katalogdatei (OB-157, DF-055), z. B. als Firmenkatalog für andere Rechner.</summary>
    /// <exception cref="StockCatalogException">Nicht schreibbar.</exception>
    public static void Export(string path, IEnumerable<LabelStock> stocks, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(stocks);
        var document = new StockCatalogDocument
        {
            Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim(),
            Stocks = stocks.Select(s => s.Clone()).ToList(),
        };
        StockCatalogFile.Write(path, document);
    }

    // ================= Eingebaute Einträge =================

    private static IReadOnlyList<LabelStock> LoadBuiltIn()
    {
        using var stream = typeof(StockCatalog).Assembly.GetManifestResourceStream("Plakette.Core.Catalog.BuiltInStocks.json")
            ?? throw new StockCatalogException(CatalogStrings.Catalog_Error_Unreadable);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var stocks = StockCatalogFile.Parse(memory.ToArray(), "BuiltInStocks.json").Stocks;
        foreach (var stock in stocks) stock.Source = StockSource.BuiltIn;
        return stocks.AsReadOnly();
    }

    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>Anzeigenamen der eingebauten Familien, Merkmale und Herkünfte (unbekannte Schlüssel erscheinen unverändert).</summary>
public static class StockNames
{
    /// <summary>Name einer Familie: eingebaute Schlüssel übersetzt, sonst der Text selbst; leer = „Ohne Familie“.</summary>
    public static string Family(string? family)
    {
        if (string.IsNullOrWhiteSpace(family)) return CatalogStrings.Catalog_Family_None;
        return CatalogStrings.ResourceManager.GetString("Catalog_Family_" + family.Trim(), CultureInfo.CurrentUICulture) ?? family.Trim();
    }

    /// <summary>Name eines Merkmals: eingebaute Schlüssel übersetzt, sonst der Text selbst.</summary>
    public static string Flag(string flag)
    {
        ArgumentNullException.ThrowIfNull(flag);
        return CatalogStrings.ResourceManager.GetString("Catalog_Flag_" + flag.Trim(), CultureInfo.CurrentUICulture) ?? flag.Trim();
    }

    /// <summary>Name einer Herkunft („Plakette“, „Firmenkatalog“, „Eigene Einträge“).</summary>
    public static string Source(StockSource source, string? companyName = null) => source switch
    {
        StockSource.BuiltIn => CatalogStrings.Catalog_Source_BuiltIn,
        StockSource.Company => companyName ?? CatalogStrings.Catalog_Source_Company,
        _ => CatalogStrings.Catalog_Source_User,
    };

    /// <summary>Die Schlüssel der eingebauten Familien (in der Reihenfolge des Katalogs).</summary>
    public static IReadOnlyList<string> BuiltInFamilies { get; } =
        ["roll", "rollInch", "shipping", "lab", "shelf", "continuous", "receipt", "sheetA4", "sheetLetter"];

    /// <summary>Die Schlüssel der eingebauten Merkmale.</summary>
    public static IReadOnlyList<string> BuiltInFlags { get; } =
        ["directThermal", "thermalTransfer", "shipping", "tube", "freezer", "slide", "bag", "shelf", "receipt", "laser"];
}
