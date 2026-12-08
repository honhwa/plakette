// SPDX-License-Identifier: MIT
using Plakette.Core.Extensibility;

namespace Plakette.Tests.TestSupport;

/// <summary>Die eingebauten Module wie in <c>Program.cs</c>: die Importer (ZPL, übrige Druckdaten, Brother-Rasterdaten, Bilder) und die Exporter.</summary>
public static class AppModules
{
    /// <summary>Ein neuer Katalog mit den eingebauten Modulen, in der Reihenfolge von <c>Program.cs</c>.</summary>
    public static ModuleCatalog Catalog()
    {
        var catalog = new ModuleCatalog();
        Core.Import.Zpl.ZplImporter.Register(catalog);
        // C18a/C18b: Druckdaten der übrigen Sprachen; C18c: Brother-Rasterdaten und Bilddateien
        Core.Import.Epl2.Epl2Importer.Register(catalog);
        Core.Import.Cpcl.CpclImporter.Register(catalog);
        Core.Import.Tspl.TsplImporter.Register(catalog);
        Core.Import.Dpl.DplImporter.Register(catalog);
        Core.Import.Sbpl.SbplImporter.Register(catalog);
        Core.Import.Jscript.JscriptImporter.Register(catalog);
        Core.Import.Raster.BrotherRasterImporter.Register(catalog);
        Core.Import.Raster.ImageFileImporter.Register(catalog);
        Core.Export.LabelExport.Register(catalog);
        return catalog;
    }
}

/// <summary>
/// Sammlung für Tests, die den Katalog der Module des Programms tauschen (nicht parallel zu anderen Tests, die
/// <see cref="PlaketteModules.Current"/> lesen).
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class GlobalModulesCollection
{
    /// <summary>Name der Sammlung.</summary>
    public const string Name = "GlobalModules";
}
