// SPDX-License-Identifier: MIT
using Plakette.UI.Designer;

namespace Plakette.Tests.Designer;

/// <summary>Rückgängig/Wiederholen mit Schnappschüssen: Grenze, Zusammenfassen, Wiederholen nach neuer Änderung.</summary>
public sealed class UndoHistoryTests
{
    private static DocumentSnapshot S(string json) => DocumentSnapshot.FromText(json);

    [Fact]
    public void Rueckgaengig_und_Wiederholen_tauschen_die_Zustaende()
    {
        var history = new UndoHistory();
        Assert.False(history.CanUndo);
        Assert.Null(history.Undo(S("a")));

        history.Record(S("a"));
        history.Record(S("b"));
        Assert.Equal("b", history.Undo(S("c"))?.Json);
        Assert.Equal("a", history.Undo(S("b"))?.Json);
        Assert.False(history.CanUndo);
        Assert.Equal(2, history.RedoCount);
        Assert.Equal("b", history.Redo(S("a"))?.Json);
        Assert.Equal("c", history.Redo(S("b"))?.Json);
        Assert.False(history.CanRedo);
        Assert.Equal(2, history.UndoCount);
    }

    [Fact]
    public void Hoechstens_1000_Schritte_die_aeltesten_fallen_weg()
    {
        var history = new UndoHistory();
        for (int i = 0; i < 1050; i++) history.Record(S("s" + i));
        Assert.Equal(UndoHistory.Limit, history.UndoCount);
        Assert.Equal(1000, UndoHistory.Limit);

        var current = "jetzt";
        string? last = null;
        int steps = 0;
        while (history.Undo(S(current)) is { } previous)
        {
            last = previous.Json;
            current = previous.Json;
            steps++;
        }
        Assert.Equal(1000, steps);
        Assert.Equal("s50", last); // s0 … s49 sind verworfen

        // Auch Wiederholen hält die Grenze ein
        for (int i = 0; i < 1000; i++) Assert.NotNull(history.Redo(S("x")));
        Assert.Equal(1000, history.UndoCount);
    }

    [Fact]
    public void Jeder_Schritt_hat_seine_Beschreibung_auch_nach_Rueckgaengig_und_Wiederholen()
    {
        var history = new UndoHistory();
        history.Record(S("a"), description: "Rechteck 1 verschieben");
        history.Record(S("b"), "inhalt", "Inhalt setzen");
        history.Record(S("b2"), "inhalt", "Inhalt setzen (2)"); // zusammengefasst: die erste Beschreibung bleibt
        history.Record(S("c"), description: "Ausrichten");
        Assert.Equal(["Ausrichten", "Inhalt setzen", "Rechteck 1 verschieben"], history.UndoDescriptions);
        Assert.Empty(history.RedoDescriptions);

        history.Undo(S("d"));
        history.Undo(S("c"));
        Assert.Equal(["Rechteck 1 verschieben"], history.UndoDescriptions);
        Assert.Equal(["Inhalt setzen", "Ausrichten"], history.RedoDescriptions);
        history.Redo(S("b"));
        Assert.Equal(["Inhalt setzen", "Rechteck 1 verschieben"], history.UndoDescriptions);
        Assert.Equal(["Ausrichten"], history.RedoDescriptions);

        // Eine neue Änderung verwirft, was sich wiederholen ließe
        history.Record(S("e"), description: "Löschen");
        Assert.Empty(history.RedoDescriptions);
        history.Clear();
        Assert.Empty(history.UndoDescriptions);
    }

    [Fact]
    public void Gleicher_Schluessel_ergibt_einen_Schritt_bis_EndMerge()
    {
        var history = new UndoHistory();
        history.Record(S("vorher"), "inhalt");
        history.Record(S("H"), "inhalt");
        history.Record(S("Ha"), "inhalt");
        Assert.Equal(1, history.UndoCount);

        history.EndMerge();
        history.Record(S("Hallo"), "inhalt");
        Assert.Equal(2, history.UndoCount);

        // Anderer Schlüssel oder ohne Schlüssel: neuer Schritt
        history.Record(S("x"), "name");
        history.Record(S("y"));
        history.Record(S("z"));
        Assert.Equal(5, history.UndoCount);

        Assert.Equal("z", history.Undo(S("jetzt"))?.Json);
        Assert.Equal("y", history.Undo(S("z"))?.Json);
        Assert.Equal("x", history.Undo(S("y"))?.Json);
        Assert.Equal("Hallo", history.Undo(S("x"))?.Json);
        Assert.Equal("vorher", history.Undo(S("Hallo"))?.Json);
    }

    [Fact]
    public void Nach_Rueckgaengig_faengt_derselbe_Schluessel_einen_neuen_Schritt_an()
    {
        var history = new UndoHistory();
        history.Record(S("a"), "k");
        Assert.Equal("a", history.Undo(S("b"))?.Json);
        history.Record(S("a"), "k");
        Assert.Equal(1, history.UndoCount);
        history.Record(S("a2"), "k");
        Assert.Equal(1, history.UndoCount);
    }

    [Fact]
    public void Neue_Aenderung_verwirft_Wiederholen()
    {
        var history = new UndoHistory();
        history.Record(S("a"));
        history.Record(S("b"));
        history.Undo(S("c"));
        Assert.True(history.CanRedo);

        history.Record(S("b2"));
        Assert.False(history.CanRedo);
        Assert.Null(history.Redo(S("x")));
        Assert.Equal(2, history.UndoCount);

        // Auch eine zusammengefasste Änderung verwirft Wiederholen
        history.Undo(S("d"));
        Assert.True(history.CanRedo);
        history.Record(S("e"), "k");
        Assert.False(history.CanRedo);
    }

    [Fact]
    public void Leeren_vergisst_alles()
    {
        var history = new UndoHistory();
        history.Record(S("a"), "k");
        history.Record(S("b"));
        history.Undo(S("c"));
        history.Clear();
        Assert.False(history.CanUndo);
        Assert.False(history.CanRedo);
        history.Record(S("d"), "k");
        Assert.Equal(1, history.UndoCount);
    }

    [Fact]
    public void Gleiche_Bilddaten_zaehlen_einmal_und_der_Speicher_ist_begrenzt()
    {
        var history = new UndoHistory();
        // 20 Mio. Zeichen = 40 MB; dieselbe Zeichenkette in allen Schritten zählt nur einmal
        var image = new string('A', 20_000_000);
        for (int i = 0; i < UndoHistory.Limit + 50; i++) history.Record(DocumentSnapshot.FromText("s" + i, image));
        Assert.Equal(UndoHistory.Limit, history.UndoCount);
        Assert.InRange(history.TotalBytes, 40_000_000, 40_100_000);

        // Viele verschiedene Bilder: die ältesten Schritte fallen weg, bis der Speicher reicht; der jüngste bleibt
        for (int i = 0; i < 6; i++) history.Record(DocumentSnapshot.FromText("b" + i, new string((char)('a' + i), 20_000_000)));
        Assert.True(history.TotalBytes <= UndoHistory.MaxBytes);
        Assert.InRange(history.UndoCount, 1, 3);
        Assert.Equal("b5", history.Undo(DocumentSnapshot.FromText("jetzt"))?.Json);

        // Auch ein einzelner Schritt über der Grenze bleibt erhalten
        history.Clear();
        history.Record(DocumentSnapshot.FromText("riesig", new string('x', (int)(UndoHistory.MaxBytes / 2) + 10)));
        Assert.Equal(1, history.UndoCount);
        history.Clear();
        Assert.Equal(0, history.TotalBytes);
    }
}
