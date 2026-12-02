// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.UI.Designer;

namespace Plakette.Tests.Designer;

/// <summary>Ebenen und Anordnung (B2) im Arbeitsstand: Ebenen, Z-Reihenfolge, Gruppen, Ausrichten, Verteilen, Baum, relative Position.</summary>
public sealed class ArrangeTests
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero));

    private static (AppState State, DesignerSession Session) Empty()
    {
        var state = AppState.OpenDemo(strict: true);
        state.NewDocument(new LabelSetup { WidthMm = 100, HeightMm = 50, Dpi = 203 });
        var session = new DesignerSession(state, Clock);
        session.Attach();
        return (state, session);
    }

    private static RectangleItem Box(DesignerSession session, double x, double y, double w = 10, double h = 10)
    {
        var item = (RectangleItem)session.Insert(new RectangleItem { WidthMm = w, HeightMm = h });
        session.Edit(_ => { item.X = x; item.Y = y; });
        return item;
    }

    // ================= Ebenen =================

    [Fact]
    public void Neue_Ebene_macht_die_Standardebene_zum_Eintrag_und_neue_Objekte_kommen_auf_die_gewaehlte()
    {
        var (state, session) = Empty();
        using var owner = state;
        var a = Box(session, 0, 0);
        Assert.Empty(session.Layers);
        var top = session.AddLayer();
        Assert.Equal(2, session.Layers.Count);
        Assert.Equal("Ebene 1", session.LayerName(session.Layers[0]));
        Assert.Equal("Ebene 2", top.Name);
        Assert.Same(top, session.SelectedLayer);
        Assert.Equal(session.Layers[0].Id, a.LayerId); // das alte Objekt bleibt unten
        var b = Box(session, 20, 0);
        Assert.Equal(top.Id, b.LayerId);
        Assert.Same(top, session.LayerOf(b));
        // Ein Schritt je Befehl (b: Einfügen und Lage, dann die Ebene)
        session.Undo(3);
        Assert.Empty(session.Layers);
    }

    [Fact]
    public void Ebenenbefehle_ausblenden_sperren_verschieben_zusammenfuehren_loeschen()
    {
        var (state, session) = Empty();
        using var owner = state;
        var a = Box(session, 0, 0);
        var second = session.AddLayer();
        var b = Box(session, 20, 0);
        var third = session.AddLayer();
        var c = Box(session, 40, 0);
        var first = session.Layers[0];

        session.HideOtherLayers(second);
        Assert.Equal([false, true, false], session.Layers.Select(l => l.VisibleInDesigner));
        Assert.Null(session.Analysis.For(a)); // im Designer ausgeblendet
        session.ShowAllLayers();
        Assert.All(session.Layers, l => Assert.True(l.VisibleInDesigner));

        session.Select([a.Id, b.Id, c.Id]);
        session.LockOtherLayers(third);
        Assert.Equal([true, true, false], session.Layers.Select(l => l.Locked));
        Assert.Equal([c.Id], session.Selection); // Objekte gesperrter Ebenen sind nicht wählbar
        session.Select([a.Id]);
        Assert.Empty(session.Selection);
        session.UnlockAllLayers();
        Assert.All(session.Layers, l => Assert.False(l.Locked));

        session.MoveLayer(third, up: false);
        Assert.Equal([first, third, second], session.Layers);
        Assert.Equal(first.Id, a.LayerId); // Objekte behalten ihre Ebene
        session.MergeDown(second);
        Assert.Equal([first, third], session.Layers);
        Assert.Equal(third.Id, b.LayerId);
        Assert.True(session.Items.IndexOf(b) > session.Items.IndexOf(c)); // oben auf der unteren Ebene

        session.MergeVisibleUnlocked();
        Assert.Single(session.Layers);
        Assert.All(session.Items, i => Assert.Equal(first.Id, i.LayerId));
        Assert.Equal([a, c, b], session.Items); // Zeichenreihenfolge bleibt

        var extra = session.AddLayer();
        session.Select([a.Id]);
        session.MoveSelectionToLayer(extra);
        Assert.Equal(extra.Id, a.LayerId);
        session.DeleteLayer(extra);
        Assert.Single(session.Layers);
        Assert.Equal(first.Id, a.LayerId); // nichts geht verloren
        Assert.False(session.DeleteLayer(first)); // die letzte bleibt
    }

    [Fact]
    public void Ebene_umbenennen_duplizieren_und_Eigenschaften_E1()
    {
        var (state, session) = Empty();
        using var owner = state;
        var a = Box(session, 5, 5);
        var layer = session.AddLayer();
        session.Select([a.Id]);
        session.MoveSelectionToLayer(layer);
        session.RenameLayer(layer, "  Hinweise ");
        Assert.Equal("Hinweise", layer.Name);
        session.EditLayer(layer, l => { l.DesignOnly = true; l.Color = "#D13438"; });
        var copy = session.DuplicateLayer(layer)!;
        Assert.Equal("Hinweise (Kopie)", copy.Name);
        Assert.True(copy.DesignOnly);
        Assert.Equal("#D13438", copy.Color);
        var copies = session.Items.Where(i => i.LayerId == copy.Id).ToList();
        Assert.Single(copies);
        Assert.NotEqual(a.Id, copies[0].Id);

        // Nur Entwurf wird nie gedruckt; die Druckbedingung entscheidet je Etikett
        Assert.DoesNotContain("^FO" + Units.ToDots(5, 203), Core.Zpl.ZplWriter.Write(state.Document, ResolvedLabel.Empty, 1));
        session.EditLayer(layer, l => { l.DesignOnly = false; l.PrintCondition = new LabelCondition { Left = "x", Operator = ConditionOperator.Equal, Right = "y" }; });
        session.EditLayer(copy, l => l.DesignOnly = false);
        using var arrangement = LabelArrangement.Arrange(state.Document, ResolvedLabel.Empty, RenderTarget.Print);
        Assert.Equal([copies[0].Id], arrangement.Items.Select(p => p.Item.Id));
    }

    [Fact]
    public void Schalter_im_Baum_sichtbar_druckbar_gesperrt()
    {
        var (state, session) = Empty();
        using var owner = state;
        var a = Box(session, 0, 0);
        session.SetItemFlag(a, ItemFlag.Printable, false);
        Assert.False(a.Printable);
        Assert.False(session.Analysis.For(a)!.Printed);
        session.SetItemFlag(a, ItemFlag.Locked, true);
        Assert.True(session.IsLocked(a));
        session.Select([a.Id]);
        Assert.Empty(session.MovableSelection);
        session.SetItemFlag(a, ItemFlag.Visible, false);
        Assert.Null(session.Analysis.For(a));
        Assert.Equal(3, session.History.UndoCount - 2);

        var layer = session.AddLayer();
        session.SetLayerFlag(layer, ItemFlag.Printable, false);
        Assert.True(layer.DesignOnly);
        session.SetLayerFlag(layer, ItemFlag.Visible, false);
        Assert.False(layer.VisibleInDesigner);
        session.SetLayerFlag(layer, ItemFlag.Locked, true);
        Assert.True(layer.Locked);
    }

    // ================= Z-Reihenfolge =================

    [Fact]
    public void Reihenfolge_vor_zurueck_ganz_vorn_ganz_hinten_je_Ebene()
    {
        var (state, session) = Empty();
        using var owner = state;
        var a = Box(session, 0, 0);
        var b = Box(session, 10, 0);
        var c = Box(session, 20, 0);
        var d = Box(session, 30, 0);
        session.Select([a.Id]);
        session.BringToFront();
        Assert.Equal([b, c, d, a], session.Items);
        session.SendToBack();
        Assert.Equal([a, b, c, d], session.Items);
        session.Select([b.Id, c.Id]);
        session.MoveInOrder(forward: true);
        Assert.Equal([a, d, b, c], session.Items);
        session.MoveInOrder(forward: false);
        session.MoveInOrder(forward: false);
        Assert.Equal([b, c, a, d], session.Items);
        Assert.Equal("Reihenfolge von 2 Elementen ändern", session.History.UndoDescriptions[0]);

        // Mit Ebenen: nur innerhalb der eigenen Ebene, die anderen bleiben an ihren Plätzen
        var top = session.AddLayer();
        session.Select([a.Id]);
        session.MoveSelectionToLayer(top);
        session.Select([b.Id]);
        session.BringToFront();
        Assert.Equal(top.Id, a.LayerId);
        Assert.Equal(top.Id, session.Items.Last().LayerId);
        var bottom = session.Items.Where(i => i.LayerId != top.Id).ToList();
        Assert.Equal([c, d, b], bottom);
    }

    // ================= Gruppen =================

    [Fact]
    public void Gruppieren_setzt_den_Rahmen_auf_die_Kinder_und_Aufheben_stellt_alles_her()
    {
        var (state, session) = Empty();
        using var owner = state;
        var a = Box(session, 10, 5, 20, 10);
        var b = Box(session, 40, 20, 10, 10);
        var c = Box(session, 70, 30);
        session.Select([a.Id, b.Id]);
        Assert.True(session.CanGroup);
        var group = session.GroupSelection()!;
        Assert.Equal([group.Id], session.Selection);
        Assert.Equal((10.0, 5.0, 40.0, 25.0), (group.X, group.Y, group.WidthMm, group.HeightMm));
        Assert.Equal([a, b], group.Items);
        Assert.Equal((0.0, 0.0), (a.X, a.Y));
        Assert.Equal((30.0, 15.0), (b.X, b.Y));
        Assert.Null(a.LayerId);
        Assert.Equal([group, c], session.Items); // an der Stelle des obersten gruppierten
        // Vorschau = Druck: die Kinder liegen, wo sie waren
        Assert.Equal(new RectMm(40, 20, 10, 10), session.ModelBoundsOf(b));
        Assert.Equal("2 Elemente gruppieren", session.History.UndoDescriptions[0]);

        // Verschieben bewegt nur die Gruppe
        session.Nudge(1, 0, fine: false);
        Assert.Equal(11, group.X);
        Assert.Equal(30, b.X);

        session.Edit(_ => { group.Printable = false; group.Locked = true; });
        session.Select([group.Id]);
        Assert.True(session.CanUngroup);
        session.UngroupSelection();
        Assert.Equal([a, b, c], session.Items);
        Assert.Equal((11.0, 5.0), (a.X, a.Y));
        Assert.Equal((41.0, 20.0), (b.X, b.Y));
        Assert.False(a.Printable); // erbt von der Gruppe
        Assert.True(b.Locked);
        Assert.Equal(2, session.Selection.Count);
    }

    [Fact]
    public void Gruppieren_macht_Bezuege_ueber_die_Grenze_absolut()
    {
        var (state, session) = Empty();
        using var owner = state;
        var a = Box(session, 10, 10);
        var b = Box(session, 0, 30);
        var outside = Box(session, 0, 0);
        session.Edit(_ =>
        {
            b.RelativeX = new HorizontalPlacement { Reference = PositionReference.Object, ObjectId = a.Id, Edge = HorizontalEdge.Right, OffsetMm = 5 };
            outside.RelativeY = new VerticalPlacement { Reference = PositionReference.Object, ObjectId = a.Id, Edge = VerticalEdge.Bottom, OffsetMm = 2 };
            a.RelativeY = new VerticalPlacement { Reference = PositionReference.Label, OffsetMm = 10 };
        });
        double outsideY = session.ModelBoundsOf(outside).Y;
        session.Select([a.Id, b.Id]);
        session.GroupSelection();
        Assert.NotNull(b.RelativeX); // Bezug im selben Behälter bleibt
        Assert.Null(a.RelativeY); // „Etikett“ hieße in der Gruppe deren Rahmen
        Assert.Null(outside.RelativeY); // Bezug über die Grenze
        Assert.Equal(outsideY, session.ModelBoundsOf(outside).Y, 2);
    }

    [Fact]
    public void Kinder_einer_Gruppe_waehlen_verschieben_und_im_Baum_umhaengen()
    {
        var (state, session) = Empty();
        using var owner = state;
        var a = Box(session, 10, 10);
        var b = Box(session, 30, 10);
        var c = Box(session, 60, 30);
        session.Select([a.Id, b.Id]);
        var group = session.GroupSelection()!;
        // Klick wählt die Gruppe, betreten wählt das Kind, Alt wählt das Kind direkt
        Assert.Same(group, session.SelectableFor(a, deep: false));
        Assert.Same(a, session.SelectableFor(a, deep: true));
        session.EnterGroup(group);
        Assert.Same(a, session.SelectableFor(a, deep: false));
        session.Select([a.Id]);
        session.Nudge(0, 1, fine: false);
        Assert.Equal(1, a.Y); // in den Koordinaten der Gruppe

        // Im Baum: c in die Gruppe ziehen (Lage bleibt), a heraus auf die Seite
        Assert.True(session.MoveItem(c, group, null, group.Items.Count));
        Assert.Contains(c, group.Items);
        Assert.Equal(new RectMm(60, 30, 10, 10), session.ModelBoundsOf(c));
        Assert.True(session.MoveItem(a, null, null, 0));
        Assert.Same(a, session.Items[0]);
        Assert.Equal(new RectMm(10, 11, 10, 10), session.ModelBoundsOf(a));
        Assert.False(session.MoveItem(group, group, null, 0)); // nicht in sich selbst
    }

    [Fact]
    public void Groesse_einer_Gruppe_skaliert_die_Kinder()
    {
        var (state, session) = Empty();
        using var owner = state;
        var a = Box(session, 0, 0, 10, 10);
        var text = (TextItem)session.Insert(new TextItem { Content = "A", FontHeightMm = 4 });
        session.Edit(_ => { text.X = 10; text.Y = 10; });
        session.Select([a.Id, text.Id]);
        var group = session.GroupSelection()!;
        double width = group.WidthMm, height = group.HeightMm;
        session.Edit(_ => ItemSizes.Set(group, width * 2, height * 2));
        Assert.Equal(20, a.WidthMm, 6);
        Assert.Equal(20, text.X, 6);
        Assert.Equal(8, text.FontHeightMm, 6);
    }

    // ================= Ausrichten und Verteilen =================

    [Fact]
    public void Ausrichten_Kanten_am_aeussersten_Mitte_am_ersten_und_mit_Strg_am_Etikett()
    {
        var (state, session) = Empty();
        using var owner = state;
        var a = Box(session, 10, 10, 20, 10);
        var b = Box(session, 50, 30, 10, 10);
        session.Select([b.Id, a.Id]); // b zuerst gewählt
        session.Align(AlignMode.CenterHorizontal);
        Assert.Equal(55, b.X + 5);
        Assert.Equal(45, a.X); // Mitte von a auf die Mitte von b
        session.Align(AlignMode.Left);
        Assert.Equal((45.0, 45.0), (a.X, b.X));
        session.Align(AlignMode.Bottom, toLabel: true);
        Assert.Equal((40.0, 40.0), (a.Y, b.Y));
        session.Align(AlignMode.Right, toLabel: true);
        Assert.Equal((80.0, 90.0), (a.X, b.X));
        Assert.Equal("Elemente rechts ausrichten", session.History.UndoDescriptions[0]);
    }

    [Fact]
    public void Verteilen_mit_gleichen_Abstaenden_zwischen_den_aeussersten_und_ueber_das_Etikett()
    {
        var (state, session) = Empty();
        using var owner = state;
        var a = Box(session, 0, 0, 10, 10);
        var b = Box(session, 15, 0, 10, 10);
        var c = Box(session, 70, 0, 20, 10);
        session.Select([a.Id, b.Id]);
        Assert.False(session.Distribute(DistributeMode.Horizontal, toLabel: false)); // erst ab drei
        session.Select([a.Id, b.Id, c.Id]);
        session.Distribute(DistributeMode.Horizontal, toLabel: false);
        // Strecke 0 … 90, Breiten 40: zwei Lücken zu je 25
        Assert.Equal((0.0, 35.0, 70.0), (a.X, b.X, c.X));
        session.Distribute(DistributeMode.Horizontal, toLabel: true);
        // Etikett 100: 4 Lücken zu je 15
        Assert.Equal((15.0, 40.0, 65.0), (a.X, b.X, c.X));
        session.Select([a.Id]);
        session.Distribute(DistributeMode.Vertical, toLabel: true);
        Assert.Equal(20, a.Y);
        Assert.Equal("Senkrecht verteilen", session.History.UndoDescriptions[0]);
    }

    [Fact]
    public void Gesperrte_Objekte_bleiben_beim_Ausrichten_stehen_und_Sperren_schaltet_um()
    {
        var (state, session) = Empty();
        using var owner = state;
        var a = Box(session, 10, 10);
        var b = Box(session, 50, 10);
        session.Select([a.Id, b.Id]);
        session.ToggleLocked();
        Assert.True(a.Locked && b.Locked);
        Assert.False(session.Align(AlignMode.Left));
        session.ToggleLocked();
        Assert.False(a.Locked || b.Locked);
        Assert.Equal("2 Elemente entsperren", session.History.UndoDescriptions[0]);
    }

    // ================= Relative Position =================

    [Fact]
    public void Relative_Position_zeigt_die_berechnete_Lage_und_Umstellen_haelt_das_Objekt()
    {
        var (state, session) = Empty();
        using var owner = state;
        var a = Box(session, 10, 10, 20, 10);
        var b = Box(session, 60, 30, 10, 10);
        session.SetRelative(b, horizontal: true, PositionReference.Object, a.Id, farEdge: true);
        Assert.Equal(PositionReference.Object, b.RelativeX!.Reference);
        Assert.Equal(30, b.RelativeX.OffsetMm, 6); // 60 − rechte Kante 30
        Assert.Equal(60, b.X, 0.1); // X ist die berechnete Lage (auf Druckerpunkte gerundet)

        // a wird breiter: b folgt, X zeigt die berechnete Lage (in Punkten gerundet)
        session.Edit(_ => a.WidthMm = 30);
        Assert.Equal(70, b.X, 0.2);
        Assert.Equal(70, session.ModelBoundsOf(b).X, 0.2);

        // Verschieben ändert den Abstand, nicht X allein
        session.Select([b.Id]);
        session.Nudge(1, 0, fine: false);
        Assert.Equal(31, b.RelativeX.OffsetMm, 6);

        // Zurück auf absolut: das Objekt bleibt
        double x = b.X;
        session.SetRelative(b, horizontal: true, null, null, false);
        Assert.Null(b.RelativeX);
        Assert.Equal(x, b.X, 6);

        session.SetRelative(b, horizontal: false, PositionReference.Label, null, farEdge: true);
        Assert.Equal(-20, b.RelativeY!.OffsetMm, 0.01); // Unterkante Etikett 50, Ankerpunkt bei 30
    }

    [Fact]
    public void Baum_folgt_der_Reihenfolge_und_Ebenen()
    {
        var (state, session) = Empty();
        using var owner = state;
        var a = Box(session, 0, 0);
        var b = Box(session, 20, 0);
        Assert.Equal([a, b], session.AllItems);
        session.Select([a.Id, b.Id]);
        var group = session.GroupSelection()!;
        Assert.Equal([group, a, b], session.AllItems);
        Assert.Equal([group], session.TopmostOfSelection());
        Assert.Same(group, session.TopLevelOf(b));
        Assert.Equal([group], session.AncestorsOf(b));
    }
}
