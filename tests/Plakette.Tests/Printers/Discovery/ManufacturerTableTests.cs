// SPDX-License-Identifier: MIT
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Model;

namespace Plakette.Tests.Printers.Discovery;

/// <summary>Bausteine, die Profile in den Katalog bringen (Spezifikation 0.3 §7 C2, C4, C5).</summary>
public enum ProfileBlock
{
    /// <summary>C2 – cab JScript.</summary>
    C2,
    /// <summary>C4 – Brother QL.</summary>
    C4,
    /// <summary>C5 – Emulationsprofile.</summary>
    C5,
}

/// <summary>
/// Überspringt einen Test, solange der Baustein, der die Profile anlegt (C2, C4, C5), nicht zusammengeführt ist (Spezifikation
/// 0.3 §4.4: C6 darf die Kennungen vorher verwenden). Ob er zusammengeführt ist, zeigt der Katalog unabhängig von den
/// geprüften Kennungen: C2 bringt Profile der Sprache JScript, C4 der Sprache Brother QL, C5 Profile, die weder aus 0.2
/// stammen noch zu C2/C4 gehören. Heißt eine Kennung nach dem Zusammenführen anders als in der Herstellertabelle, läuft
/// der Test also und schlägt fehl, statt sich weiter zu überspringen.
/// </summary>
public sealed class ProfilesMergedFactAttribute : FactAttribute
{
    /// <summary>Die Profil-Kennungen aus 0.2 (damals der ganze Katalog).</summary>
    internal static readonly string[] CoreIds = ["zpl-4in", "zpl-6in", "zpl-8in", "zpl-mobile", "epl2", "cpcl-mobile", "tspl", "dpl", "sbpl", "raster"];

    /// <summary>Test, sobald der Baustein <paramref name="block"/> Profile im Katalog hat.</summary>
    public ProfilesMergedFactAttribute(ProfileBlock block)
    {
        if (!IsMerged(block)) Skip = $"Profile von {block} noch nicht im Katalog (Baustein nicht zusammengeführt).";
    }

    /// <summary>Hat der Katalog (ohne Testprofile) Profile dieses Bausteins?</summary>
    internal static bool IsMerged(ProfileBlock block) => PrinterProfiles.All.Any(p => block switch
    {
        ProfileBlock.C2 => p.Language == PrinterLanguage.Jscript,
        ProfileBlock.C4 => p.Language == PrinterLanguage.BrotherQl,
        _ => !CoreIds.Contains(p.Id, StringComparer.OrdinalIgnoreCase) && p.Language is not (PrinterLanguage.Jscript or PrinterLanguage.BrotherQl),
    });
}

/// <summary>
/// Spezifikation 0.3 §7 C6 Nr. 2 und §10.2: Die Herstellertabelle stammt aus öffentlichen Angaben, und jede ihrer
/// Profil-Kennungen existiert nach dem Zusammenführen im Katalog mit der passenden Sprache.
/// </summary>
public sealed class ManufacturerTableTests
{
    private static readonly string[] s_core = ["zpl-4in", "dpl", "tspl", "sbpl"];

    private static IEnumerable<(string ProfileId, PrinterLanguage Language)> Ids(Func<string, bool> belongs) =>
        ManufacturerTable.ProfileIds.Where(p => belongs(p.ProfileId));

    private static void AssertInCatalog(IEnumerable<(string ProfileId, PrinterLanguage Language)> ids)
    {
        var list = ids.ToList();
        Assert.NotEmpty(list);
        foreach (var (id, language) in list)
        {
            var profile = PrinterProfiles.Find(id);
            Assert.True(profile is not null, $"Profil „{id}“ fehlt im Katalog.");
            Assert.Equal(language, profile.Language);
        }
    }

    [Fact]
    public void Profile_aus_0_2_existieren() => AssertInCatalog(Ids(s_core.Contains));

    [ProfilesMergedFact(ProfileBlock.C2)]
    public void Profile_von_C2_existieren() => AssertInCatalog(Ids(id => id.StartsWith("jscript-", StringComparison.Ordinal)));

    [ProfilesMergedFact(ProfileBlock.C4)]
    public void Profile_von_C4_existieren() => AssertInCatalog(Ids(id => id.StartsWith("brotherql-", StringComparison.Ordinal)));

    [ProfilesMergedFact(ProfileBlock.C5)]
    public void Profile_von_C5_existieren() => AssertInCatalog(Ids(id => !s_core.Contains(id)
        && !id.StartsWith("jscript-", StringComparison.Ordinal) && !id.StartsWith("brotherql-", StringComparison.Ordinal)));

    [Fact]
    public void Kennungen_wie_im_Vertrag()
    {
        // §7 C2, C4, C5: feste Kennungen
        string[] contract =
        [
            "jscript-4in", "brotherql-62mm", "cab-zpl", "honeywell-zsim", "honeywell-dsim", "brother-td-zpl", "bixolon-bplz",
            "godex-gzpl", "citizen-zpl", "toshiba-ba400-zpl", "sato-szpl", "printronix-zgl", "dpl", "tspl", "sbpl",
            // §7 C14 (Nachtrag): Brother P-touch
            "brother-pt-p710bt",
        ];
        Assert.Equal(contract.Order(StringComparer.Ordinal), ManufacturerTable.ProfileIds.Select(p => p.ProfileId).Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Eintraege_sind_eindeutig_und_ohne_Modelllisten()
    {
        // Jede Enterprise Number gehört genau einem Hersteller
        var numbers = ManufacturerTable.All.SelectMany(e => e.EnterpriseNumbers).ToList();
        Assert.Equal(numbers.Count, numbers.Distinct().Count());
        foreach (var entry in ManufacturerTable.All)
        {
            // Präfixe sind Herstellernamen (höchstens Name und Baureihe), keine Modelllisten
            Assert.InRange(entry.Prefixes.Count, 1, 2);
            Assert.All(entry.Prefixes, p => Assert.InRange(p.Split(' ').Length, 1, 2));
            if (entry.MainLanguage is null) Assert.Null(entry.MainProfileId);
        }
        // cab immer JScript, ZPL nur als Nachbildung
        var cab = ManufacturerTable.ByText("cab Muster")!;
        Assert.Equal((PrinterLanguage.Jscript, "jscript-4in", "cab-zpl"), (cab.MainLanguage!.Value, cab.MainProfileId, cab.ProfileFor(PrinterLanguage.Zpl)));
        Assert.Null(cab.ProfileFor(PrinterLanguage.Epl2));
    }

    [Theory]
    [InlineData("cab", "cab")]
    [InlineData("cab-Muster", "cab")]
    [InlineData("  CAB Muster", "cab")]
    [InlineData("Brother QL-1", "Brother")]
    [InlineData("Zebra Technologies", "Zebra")]
    [InlineData("Scab", null)]
    [InlineData("cabinet", null)]
    [InlineData("cab2 Muster", null)]
    [InlineData("Muster cab", null)]
    [InlineData("", null)]
    public void Hersteller_als_Wort_am_Anfang(string text, string? expected) => Assert.Equal(expected, ManufacturerTable.ByText(text)?.Name);
}
