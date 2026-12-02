// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;

namespace Plakette.Tests.TestSupport;

/// <summary>
/// Weitere Etiketten für cab JScript (Spezifikation 0.3 §4.7 Nr. 8, §7 C2) neben den gemeinsamen Fällen aus
/// <see cref="LanguageCases"/>: kleine Etiketten für Handfälle und die Fehlerfälle aus §7 C2 Abnahme 2.
/// </summary>
public static class C2Documents
{
    /// <summary>Eine feste Uhr für Aufträge in Tests.</summary>
    public sealed class FixedClock : IClock
    {
        /// <inheritdoc/>
        public DateTimeOffset Now => new(2026, 12, 1, 12, 0, 0, TimeSpan.FromHours(1));
    }

    /// <summary>Ein leeres Etikett an cab JScript gebunden (Lücke, ohne Schwärzung und Geschwindigkeit).</summary>
    public static LabelDocument Empty(int dpi, double widthMm, double heightMm)
    {
        var doc = new LabelDocument { Setup = { Dpi = dpi, WidthMm = widthMm, HeightMm = heightMm } };
        doc.Setup.Printer = new PrinterBinding { Language = PrinterLanguage.Jscript };
        return doc;
    }

    /// <summary>
    /// Ein Handfall bei 203 dpi: Etikett 5 × 5 mm (Mindestmaß des Modells; 40 × 40 Punkte im Punktraster 203/25,4) mit
    /// einem gefüllten Rechteck oben links, 8 Punkte breit (8 · 25,4 / 203 = 1,0010 mm) und 1 Punkt hoch
    /// (25,4 / 203 = 0,1251 mm). Im 8 × 2-Ausschnitt oben links ist also die erste Zeile schwarz und die zweite weiß; alles
    /// andere ist weiß. Die Strichstärke steht ebenfalls auf einem Punkt, denn ein Rechteck ist mindestens so hoch wie
    /// seine Strichstärke (Standard 0,5 mm = 4 Punkte), auch ohne Umriss.
    /// </summary>
    public static LabelDocument TopLeftBar()
    {
        var doc = Empty(203, 5, 5);
        doc.Items.Add(new RectangleItem { Id = "f", X = 0, Y = 0, WidthMm = 8 * 25.4 / 203, HeightMm = 25.4 / 203, ThicknessMm = 25.4 / 203, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid });
        return doc;
    }

    /// <summary>Schneiden nach je 2 Etiketten mit Zähler – mehrere Blöcke, also „noch nicht gedruckt“ (<c>setup.cutter.count</c>).</summary>
    public static PrintJob EveryNWithCounter()
    {
        var doc = Empty(203, 30, 15);
        doc.Setup.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = 2 };
        doc.Variables.Add(new CounterVariable { Name = "N", Start = 1 });
        doc.Items.Add(new TextItem { Id = "t", X = 2, Y = 2, Content = "{N}", FontHeightMm = 4 });
        return Job(doc, 3, 1);
    }

    /// <summary>Schneiden nach je 2 Etiketten ohne Zähler, aber mit mehr als 9 999 Etiketten (zwei Blöcke).</summary>
    public static PrintJob EveryNManyCopies()
    {
        var doc = Empty(203, 20, 10);
        doc.Setup.Cutter = new CutterSettings { Mode = CutMode.EveryN, Count = 2 };
        doc.Items.Add(new LineItem { Id = "l", X = 1, Y = 1, LengthMm = 10, ThicknessMm = 0.5 });
        return Job(doc, 11, 999);
    }

    /// <summary>Schwärzung ohne Geschwindigkeit – bei cab nicht möglich (<c>setup.darkness</c>).</summary>
    public static LabelDocument DarknessWithoutSpeed()
    {
        var doc = Empty(300, 30, 15);
        doc.Setup.Darkness = 22;
        doc.Items.Add(new LineItem { Id = "l", X = 1, Y = 1, LengthMm = 10, ThicknessMm = 0.5 });
        return doc;
    }

    /// <summary>Schneidwerk mit Bedingung – „noch nicht gedruckt“ (<c>setup.cutter.condition</c>).</summary>
    public static LabelDocument CutterWithCondition()
    {
        var doc = Empty(300, 30, 15);
        doc.Setup.Cutter = new CutterSettings { Mode = CutMode.EndOfJob, Condition = new LabelCondition { Left = "1", Operator = ConditionOperator.Equal, Right = "1" } };
        return doc;
    }

    /// <summary>Druckmodus Schneiden ohne Einstellungen des Schneidwerks (schneidet nach jedem Etikett, <c>C 1</c>).</summary>
    public static LabelDocument CutterPrintMode()
    {
        var doc = Empty(203, 20, 10);
        doc.Setup.PrintMode = PrintMode.Cutter;
        doc.Items.Add(new LineItem { Id = "l", X = 1, Y = 1, LengthMm = 10, ThicknessMm = 0.5 });
        return doc;
    }

    /// <summary>Ein Auftrag ohne Eingaben.</summary>
    public static PrintJob Job(LabelDocument document, int quantity, int copies) =>
        new(document, quantity, copies, new Dictionary<string, string>(), new Dictionary<string, long>());
}
