// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Printing;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using Plakette.Tests.TestSupport;
using Plakette.UI.Printers;

namespace Plakette.Tests.Printers;

/// <summary>Regeln der Seite Drucker ohne Oberfläche: Einstellungen ändern, Netzwerk- und Dateieingaben prüfen, Anzeige.</summary>
public sealed class PrinterSetupTests
{
    private static readonly PrinterDefinition Lager = new("a1", "Lager", PrinterKind.Network, "10.0.0.9");
    private static readonly PrinterDefinition Versand = new("b2", "Versand", PrinterKind.System, "ZPL Versand", 300);

    private static PlaketteSettings Two() => SettingsStore.Normalize(new PlaketteSettings { Printers = [Lager, Versand], DefaultPrinterId = "b2" });

    [Fact]
    public void Erster_Drucker_wird_Standard_weitere_aendern_den_Standard_nicht()
    {
        var first = PrinterSetup.Add(new PlaketteSettings(), Lager);
        Assert.Equal("a1", first.DefaultPrinterId);
        var second = SettingsStore.Normalize(PrinterSetup.Add(first, Versand));
        Assert.Equal(["a1", "b2"], second.Printers.Select(p => p.Id));
        Assert.Equal("a1", second.DefaultPrinterId);
    }

    [Fact]
    public void Umbenennen_dpi_und_Standard_aendern_nur_den_einen_Drucker()
    {
        var s = Two();
        s = PrinterSetup.Rename(s, "A1", "  Lager Halle 2 ");
        Assert.Equal("Lager Halle 2", s.Printers[0].Name);
        Assert.Equal("Versand", s.Printers[1].Name);
        // Leer ändert nichts (ohne Namen fiele der Drucker beim Normalisieren weg)
        Assert.Same(s, PrinterSetup.Rename(s, "a1", "   "));

        s = PrinterSetup.SetDpi(s, "a1", 600);
        Assert.Equal(600, s.Printers[0].Dpi);
        Assert.Equal(300, s.Printers[1].Dpi);
        Assert.Equal(300, PrinterSetup.SetDpi(s, "a1", 290).Printers[0].Dpi);

        s = PrinterSetup.SetDefault(s, "a1");
        Assert.Equal("a1", s.DefaultPrinterId);
        Assert.Same(s, PrinterSetup.SetDefault(s, "gibt-es-nicht"));
    }

    [Fact]
    public void Entfernen_des_Standarddruckers_setzt_DefaultPrinterId_zurueck()
    {
        var s = PrinterSetup.Remove(Two(), "b2");
        Assert.Equal(["a1"], s.Printers.Select(p => p.Id));
        Assert.Null(s.DefaultPrinterId);
        Assert.Null(SettingsStore.Normalize(s).DefaultPrinterId);

        // Ein anderer Drucker: der Standard bleibt
        var other = PrinterSetup.Remove(Two(), "a1");
        Assert.Equal("b2", other.DefaultPrinterId);
        Assert.Same(other, PrinterSetup.Remove(other, "gibt-es-nicht"));
    }

    [Fact]
    public void Neue_Kennung_ist_eindeutig_und_hat_acht_Zeichen()
    {
        var ids = Enumerable.Range(0, 50).Select(_ => PrinterSetup.NewId([Lager, Versand])).ToArray();
        Assert.All(ids, id => Assert.Matches("^[0-9a-f]{8}$", id));
        Assert.DoesNotContain("a1", ids);
    }

    [Fact]
    public void Gleiches_Ziel_wird_erkannt()
    {
        var s = Two();
        Assert.Same(s.Printers[0], PrinterSetup.FindSameTarget(s, PrinterKind.Network, "10.0.0.9:9100"));
        Assert.Null(PrinterSetup.FindSameTarget(s, PrinterKind.Network, "10.0.0.9:9101"));
        Assert.Same(s.Printers[1], PrinterSetup.FindSameTarget(s, PrinterKind.System, "zpl versand"));
        Assert.Null(PrinterSetup.FindSameTarget(s, PrinterKind.File, "ZPL Versand"));
    }

    [Theory]
    [InlineData("192.168.1.50", "", "192.168.1.50")]
    [InlineData(" 192.168.1.50 ", " 9100 ", "192.168.1.50")]
    [InlineData("drucker.local", "6101", "drucker.local:6101")]
    [InlineData("drucker:6101", "", "drucker:6101")]
    [InlineData("drucker:9100", "", "drucker")]
    [InlineData("fe80::1", "9101", "[fe80::1]:9101")]
    [InlineData("fe80::1", "", "[fe80::1]")]
    [InlineData("[fe80::1]", "9100", "[fe80::1]")]
    [InlineData("127.0.0.1", "65535", "127.0.0.1:65535")]
    public void Netzwerkadresse_aus_Host_und_Port(string host, string port, string expected)
    {
        Assert.Equal(expected, PrinterSetup.NetworkAddress(host, port, out var error));
        Assert.Null(error);
        // Gespeichert wird, was der Druck wieder lesen kann
        Assert.NotNull(NetworkTransport.ParseAddress(expected));
    }

    [Theory]
    [InlineData("192.168.1", "", "192.168.1")]
    [InlineData("drucker", "0", "drucker:0")]
    [InlineData("drucker", "70000", "drucker:70000")]
    [InlineData("drucker", "abc", "drucker:abc")]
    [InlineData("drucker:9100", "9100", "drucker:9100:9100")]
    [InlineData("0.0.0.0", "", "0.0.0.0")]
    [InlineData("drucker halle", "", "drucker halle")]
    [InlineData("255.255.255.255", "9100", "255.255.255.255:9100")]
    public void Ungueltige_Netzwerkadresse_wird_uebersetzt_gemeldet(string host, string port, string entered)
    {
        Assert.Null(PrinterSetup.NetworkAddress(host, port, out var error));
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, PrinterStrings.Transport_Network_InvalidAddress, entered), error);
        Assert.StartsWith("„", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Ohne_Host_fehlt_die_Adresse()
    {
        Assert.Null(PrinterSetup.NetworkAddress("  ", "9100", out var error));
        Assert.Equal("Bitte Host-Namen oder IP-Adresse des Druckers eingeben.", error);
    }

    [Fact]
    public void Dateipfad_wird_geprueft_und_ergaenzt()
    {
        using var temp = new TempFolder();
        Assert.Equal(temp.File("ausgabe.zpl"), PrinterSetup.FilePath(temp.File("ausgabe.zpl"), out var error));
        Assert.Null(error);
        Assert.Equal(temp.File("ausgabe.zpl"), PrinterSetup.FilePath("\"" + temp.File("ausgabe") + "\"", out _));
        Assert.Equal(temp.File("ausgabe.txt"), PrinterSetup.FilePath(temp.File("ausgabe.txt"), out _));

        Assert.Null(PrinterSetup.FilePath("", out error));
        Assert.Equal("Bitte den Pfad der .zpl-Datei eingeben.", error);

        var missing = temp.File("fehlt", "a.zpl");
        Assert.Null(PrinterSetup.FilePath(missing, out error));
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, PrinterStrings.Transport_File_FolderMissing, temp.File("fehlt")), error);

        Assert.Null(PrinterSetup.FilePath(temp.Path, out error));
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_File_IsFolder, temp.Path), error);

        Assert.Null(PrinterSetup.FilePath("a\0b.zpl", out error));
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_File_PathInvalid, "a\0b.zpl"), error);

        // Nie in eine Etikettdatei (auch nicht in das offene Etikett): ZPL überschriebe sie
        var label = temp.File("etikett.plakette");
        Assert.Null(PrinterSetup.FilePath(label, out error));
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, DeviceStrings.Device_File_TargetIsLabelFile, label), error);
        Assert.Null(PrinterSetup.FilePath(temp.File("ETIKETT.Plakette"), out error));
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("out.zpl")]
    [InlineData("unter/out.zpl")]
    [InlineData("./out.zpl")]
    [InlineData("../out.zpl")]
    public void Relativer_Dateipfad_wird_abgelehnt(string input)
    {
        // Ein relativer Pfad hinge vom zufälligen Arbeitsordner ab (z. B. dem Programmordner)
        Assert.Null(PrinterSetup.FilePath(input, out var error));
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_File_PathRelative, input), error);
    }

    [WindowsFact]
    public void Relativer_Dateipfad_unter_Windows_auch_ohne_Laufwerk_oder_ohne_Ordner()
    {
        foreach (var input in new[] { "C:out.zpl", "\\out.zpl", "CON" })
        {
            Assert.Null(PrinterSetup.FilePath(input, out var error));
            Assert.Equal(string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_File_PathRelative, input), error);
        }
    }

    [WindowsFact]
    public void Ungueltige_Dateinamen_unter_Windows_werden_abgelehnt()
    {
        using var temp = new TempFolder();
        foreach (var name in new[] { "a?b.zpl", "a*b.zpl", "a<b.zpl", "a>b.zpl", "a|b.zpl", "a:b.zpl", "CON", "con.zpl", "NUL.txt", "LPT1", "COM9.zpl", "PRN ", "a.zpl.", "COM¹", "com².zpl", "LPT³.txt", "lpt¹" })
        {
            var input = temp.Path + "\\" + name;
            Assert.Null(PrinterSetup.FilePath(input, out var error));
            Assert.Equal(string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_File_PathInvalid, input.Trim()), error);
        }
        // Ähnliche, aber erlaubte Namen
        foreach (var name in new[] { "CONSOLE.zpl", "com10.zpl", "lpt.zpl", "nul-test.zpl", "a.b.zpl", "COM⁴.zpl" })
            Assert.Equal(temp.File(name), PrinterSetup.FilePath(temp.File(name), out _));
    }

    [Fact]
    public void Zu_langer_Dateiname_wird_abgelehnt_auch_erst_mit_der_angehaengten_Endung()
    {
        using var temp = new TempFolder();
        // 255 Zeichen gehen, 256 nicht – auch wenn erst „.zpl“ den Namen zu lang macht
        var longest = new string('a', PrinterSetup.MaxFileNameLength - 4);
        Assert.Equal(temp.File(longest + ".zpl"), PrinterSetup.FilePath(temp.File(longest), out var error));
        Assert.Null(error);
        foreach (var input in new[] { temp.File(longest + "a"), temp.File(new string('b', PrinterSetup.MaxFileNameLength - 3) + ".zpl") })
        {
            Assert.Null(PrinterSetup.FilePath(input, out error));
            Assert.Equal(string.Format(CultureInfo.CurrentCulture, PrinterStrings.Printers_File_PathInvalid, input), error);
        }
        Assert.True(PrinterSetup.IsValidFileName(new string('a', PrinterSetup.MaxFileNameLength)));
        Assert.False(PrinterSetup.IsValidFileName(new string('a', PrinterSetup.MaxFileNameLength + 1)));
    }

    [Fact]
    public void Dateiname_mit_unzulaessigen_Zeichen_ist_ungueltig()
    {
        Assert.True(PrinterSetup.IsValidFileName("etiketten.zpl"));
        Assert.False(PrinterSetup.IsValidFileName(""));
        Assert.False(PrinterSetup.IsValidFileName("a/b.zpl"));
        Assert.False(PrinterSetup.IsValidFileName("a\0b.zpl"));
        Assert.Equal(OperatingSystem.IsWindows(), !PrinterSetup.IsValidFileName("a?b.zpl"));
        Assert.Equal(OperatingSystem.IsWindows(), !PrinterSetup.IsValidFileName("CON.zpl"));
    }

    [Fact]
    public void Anzeige_von_Art_Ziel_Name_und_dpi_Hinweis()
    {
        Assert.Equal("Netzwerk · 10.0.0.9:9100", PrinterSetup.Summary(Lager));
        Assert.Equal("System-Warteschlange · ZPL Versand", PrinterSetup.Summary(Versand));
        Assert.Equal("Datei · C:\\x\\a.zpl", PrinterSetup.Summary(new PrinterDefinition("f", "F", PrinterKind.File, "C:\\x\\a.zpl")));
        Assert.Equal("Etikett ist für 203 dpi angelegt, Drucker hat 300 dpi", PrinterSetup.DpiHint(203, 300));
        Assert.Null(PrinterSetup.DpiHint(300, 300));
        Assert.Equal("drucker", PrinterSetup.SuggestedName(PrinterKind.Network, "drucker:6101"));
        Assert.Equal("a.zpl", PrinterSetup.SuggestedName(PrinterKind.File, Path.Combine(Path.GetTempPath(), "a.zpl")));
        Assert.Equal("Queue 1", PrinterSetup.SuggestedName(PrinterKind.System, "Queue 1"));
    }
}
