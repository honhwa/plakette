// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;

namespace Plakette.Tests.Printing.Languages.Emulation;

/// <summary>Gemeinsames für die Tests der Emulationsprofile (Spezifikation 0.3 §7 C5).</summary>
internal static class EmulationTestSupport
{
    /// <summary>Die Kennungen der Profile aus §7 C5 in der Reihenfolge der Spezifikation.</summary>
    public static readonly string[] ProfileIds =
    [
        "cab-zpl", "honeywell-zsim", "honeywell-dsim", "brother-td-zpl", "bixolon-bplz", "godex-gzpl", "citizen-zpl",
        "toshiba-ba400-zpl", "sato-szpl", "printronix-zgl",
    ];

    /// <summary>Feste Uhr der Tests.</summary>
    public static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1)));

    /// <summary>Profil mit dieser Kennung (muss es geben).</summary>
    public static PrinterProfile Profile(string id) => PrinterProfiles.Find(id) ?? throw new InvalidOperationException(id);

    /// <summary>Ein einfaches Etikett 50 × 25 mm bei 203 dpi mit einer Linie und einem Text.</summary>
    public static LabelDocument Label()
    {
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = 50, HeightMm = 25 } };
        doc.Items.Add(new LineItem { Id = "linie", Name = "Linie", X = 2, Y = 2, LengthMm = 30, ThicknessMm = 0.5 });
        doc.Items.Add(new TextItem { Id = "text", Name = "Text", X = 2, Y = 6, Content = "Plakette", FontHeightMm = 3 });
        return doc;
    }

    /// <summary>Eine gestrichelte Ellipse: ZPL schreibt sie als Grafik (<c>^GFA</c>).</summary>
    public static EllipseItem Graphic() => new() { Id = "ellipse", Name = "Ellipse", X = 20, Y = 10, WidthMm = 20, HeightMm = 10, OutlineStyle = LineStyle.Dashed };

    /// <summary>Schreibt einen Auftrag wie der gemeinsame Druckweg (§4.2) mit dem Profil <paramref name="profileId"/> (null = ohne).</summary>
    public static (string Text, byte[] Bytes, List<PrintWarning> Warnings) Write(LabelDocument doc, string? profileId, int quantity = 1, int copies = 1)
    {
        var job = new PrintJob(doc, quantity, copies, new Dictionary<string, string>(), new Dictionary<string, long>());
        var engine = LabelDataEngine.ForJob(job, Clock);
        var profile = profileId is null ? null : Profile(profileId);
        var language = PrinterLanguages.Resolve(doc, profile is null ? null : new PrinterDefinition("p", "P", PrinterKind.File, "x") { Language = profile.Language, ProfileId = profile.Id });
        var warnings = new List<PrintWarning>();
        var bytes = PrinterLanguages.WriteJobBytes(job, engine, language, long.MaxValue, CancellationToken.None, null, profile, profile is null ? null : warnings);
        return (Encoding.UTF8.GetString(bytes), bytes, warnings);
    }

    /// <summary>Zahl der Vorkommen von <paramref name="part"/>.</summary>
    public static int Count(string text, string part) => text.Split(part).Length - 1;
}
