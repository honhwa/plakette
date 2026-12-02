// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;

namespace Plakette.Core.Devices.Profiles;

/// <summary>
/// Ein ZPL-Befehl in erzeugten Bytes: Name mit Präfix (z. B. <c>^XA</c>, <c>~HS</c>, <c>^A</c>), Lage und Parameter. Die
/// Parameter bleiben Bytes des Auftrags (kein Text je Befehl) und werden erst gelesen, wenn eine Einschränkung sie braucht –
/// ein großer Auftrag mit vielen Grafiken und Feldern kostet so kaum zusätzlichen Speicher.
/// </summary>
/// <param name="Name">Befehl mit Präfix, in Großbuchstaben, immer mit den Standardpräfixen <c>^</c> bzw. <c>~</c>.</param>
/// <param name="Offset">Lage des Präfixzeichens in den Bytes.</param>
/// <param name="Data">Bytes der Parameter bis zum nächsten Befehl (höchstens <see cref="EmulationCommandCheck.MaxParameterBytes"/>).</param>
internal readonly record struct ZplCommand(string Name, long Offset, ReadOnlyMemory<byte> Data)
{
    /// <summary>Text bis zum nächsten Befehl (ohne Zeilenende am Ende); bei <c>^FD</c> die Felddaten. Bei jedem Aufruf neu gelesen.</summary>
    public string Parameters => Encoding.UTF8.GetString(Data.Span).TrimEnd('\r', '\n');
}

/// <summary>
/// Spezifikation 0.3 §4.4, §7 C5: die Prüfung eines ZPL-Auftrags für eine ZPL-Emulation anderer Hersteller. Vor dem Schreiben
/// bekommt der Erzeuger eine Kopie des Etiketts ohne die ausgelassenen Einstellungen des Profils und ohne komprimierte
/// Grafik (<see cref="Prepare"/>); nach dem Schreiben werden die Bytes in Befehle zerlegt und gegen die öffentliche
/// Befehlsliste des Herstellers, die abgeschalteten Fähigkeiten des Profils und die bekannten Einschränkungen einzelner
/// Befehle geprüft (<see cref="Check"/>). Jeder Fund ist eine Warnung <c>print.profileOmitted</c> mit Befehl und betroffener
/// Einstellung bzw. betroffenem Objekt – nie still weggelassen, nie ein Fehler.
/// </summary>
internal static class EmulationCommandCheck
{
    /// <summary>Pfad der Grafikkompression relativ zum Etikett.</summary>
    internal const string CompressionPath = "setup.print.graphicCompression";

    /// <summary>Höchstens so viele Bytes Parameter liest die Prüfung je Befehl (Grafikdaten u. Ä. braucht sie nicht).</summary>
    internal const int MaxParameterBytes = 4096;

    /// <summary>Befehle der Druckerzähler und der Druckeruhr (ZPL-Referenz: <c>^SN</c>, <c>^SF</c>, <c>^FC</c>, <c>^SO</c>).</summary>
    private static readonly HashSet<string> s_counterCommands = new(StringComparer.Ordinal) { "^SN", "^SF", "^FC", "^SO" };

    // ================= Vor dem Schreiben =================

    /// <summary>
    /// Das Dokument, das der Erzeuger für <paramref name="profile"/> schreibt: ohne die Einstellungen aus
    /// <see cref="ProfileNotes.OmittedSettings"/> (zurück auf den Standard, Pfade unter <c>setup.</c> bzw. im Etikett) und –
    /// wenn <paramref name="graphics"/> gilt und das Profil keine komprimierte Grafik kann – mit <c>None</c> statt einer
    /// Kompression. Ohne etwas zu ändern das Dokument selbst; sonst eine Kopie, die Seiten, Objekte, Variablen und
    /// Datenquellen mit dem Original teilt (das Original bleibt unverändert).
    /// </summary>
    /// <param name="document">Das Etikett des Auftrags.</param>
    /// <param name="profile">Das Profil des Druckers.</param>
    /// <param name="graphics">Der Erzeuger komprimiert Grafik nach dem Etikett (ZPL-Erzeuger); false = Grafikmodus bzw. andere Sprache.</param>
    /// <param name="compressionWarning">
    /// Die Warnung zur abgeschalteten Kompression; null = keine. Sie gilt nur, wenn der Auftrag tatsächlich eine Grafik
    /// eines Objekts enthält – der Aufrufer gibt sie deshalb an <see cref="Check"/> weiter, das sie nur bei einem <c>^GF</c>
    /// im Feld eines Objekts bzw. einer beim Store abgelegten Grafik eines Objekts meldet.
    /// </param>
    internal static LabelDocument Prepare(LabelDocument document, PrinterProfile profile, bool graphics, out PrintWarning? compressionWarning)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(profile);
        compressionWarning = null;
        var omitted = (profile.Notes?.OmittedSettings ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        var compression = document.PrimaryLabel.Setup?.Print?.GraphicCompression ?? GraphicCompression.None;
        bool uncompress = graphics && !profile.CompressedGraphics && compression != GraphicCompression.None;
        if (omitted.Count == 0 && !uncompress) return document;

        var label = document.PrimaryLabel;
        var node = JsonSerializer.SerializeToNode(label, LabelFile.JsonOptions)!.AsObject();
        bool changed = false;
        foreach (var path in omitted) changed |= Remove(node, path);
        if (uncompress)
        {
            changed |= Remove(node, CompressionPath);
            compressionWarning = new PrintWarning(ProfileWarnings.OmittedCode,
                Format(EmulationStrings.Emulation_Warning_Compression, compression.ToString().ToUpperInvariant()), CompressionPath);
        }
        if (!changed) return document;
        return WithPrimaryLabel(document, label, node);
    }

    /// <summary>
    /// Eine Kopie von <paramref name="document"/>, deren erstes Etikett aus <paramref name="node"/> gelesen ist (ohne Seiten,
    /// Variablen, Funktionen und Datenquellen: die bleiben die des Originals, damit Objekte und Daten-Engine dieselben sind).
    /// </summary>
    private static LabelDocument WithPrimaryLabel(LabelDocument document, LabelDefinition label, JsonObject node)
    {
        foreach (var shared in new[] { "pages", "variables", "functions", "databases", "databaseLinks" })
            if (Key(node, shared) is { } key) node.Remove(key);
        var copy = node.Deserialize<LabelDefinition>(LabelFile.JsonOptions)!;
        copy.Pages = label.Pages;
        copy.Variables = label.Variables;
        copy.Functions = label.Functions;
        copy.Databases = label.Databases;
        copy.DatabaseLinks = label.DatabaseLinks;
        var labels = new List<LabelDefinition>(document.Labels ?? []);
        int index = labels.FindIndex(l => ReferenceEquals(l, label));
        if (index < 0) labels.Insert(0, copy);
        else labels[index] = copy;
        var view = new LabelDocument
        {
            FormatVersion = document.FormatVersion,
            Labels = labels,
            Forms = document.Forms,
            StartFormId = document.StartFormId,
            SolutionVariables = document.SolutionVariables,
            Assets = document.Assets,
            Protection = document.Protection,
            Extra = document.Extra,
        };
        // Relative Bildpfade wie im Original auflösen
        ImageSources.SetBaseDirectory(view, ImageSources.BaseDirectory(document));
        return view;
    }

    /// <summary>Entfernt den Wert unter <paramref name="path"/> (Namen ohne Groß-/Kleinschreibung); true = es gab ihn.</summary>
    private static bool Remove(JsonObject root, string path)
    {
        var parts = path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;
        JsonObject current = root;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (Key(current, parts[i]) is not { } key || current[key] is not JsonObject next) return false;
            current = next;
        }
        return Key(current, parts[^1]) is { } last && current.Remove(last);
    }

    /// <summary>Der tatsächliche Schlüssel zu <paramref name="name"/> (ohne Groß-/Kleinschreibung); null = keiner.</summary>
    private static string? Key(JsonObject node, string name) =>
        node.Select(p => p.Key).FirstOrDefault(k => k.Equals(name, StringComparison.OrdinalIgnoreCase));

    // ================= Nach dem Schreiben =================

    /// <summary>
    /// Prüft die erzeugten ZPL-Bytes eines Auftrags für <paramref name="profile"/>: Befehle außerhalb der Befehlsliste des
    /// Herstellers (<see cref="ProfileNotes.SupportedZplCommands"/>), Befehle abgeschalteter Fähigkeiten (RFID, Druckerzähler
    /// und -uhr) und Befehle mit bekannten Einschränkungen des Profils. Jede Warnung erscheint je Befehl und Ziel einmal.
    /// </summary>
    /// <param name="document">Das Etikett, wie der Benutzer es hat (für Namen der Objekte, Einstellungen, eigene Befehle).</param>
    /// <param name="bytes">Die erzeugten Bytes (UTF-8-ZPL).</param>
    /// <param name="profile">Das Profil des Druckers.</param>
    /// <param name="spans">Lage der Felder je Objekt in <paramref name="bytes"/> (Kennung, Anfang, Länge); null = unbekannt.</param>
    /// <param name="graphicsWarning">
    /// Warnung, die nur gilt, wenn der Auftrag eine Grafik (<c>^GF</c>) eines Objekts enthält (abgeschaltete Kompression aus
    /// <see cref="Prepare"/>; mit <paramref name="spans"/> zählt nur ein <c>^GF</c> im Feld eines Objekts, ohne jedes); sie
    /// steht dann als erste in der Liste. null = keine.
    /// </param>
    /// <param name="storedGraphic">
    /// Der Erzeuger hat eine Grafik eines Objekts aus dessen Feld als eigene Datei (<c>~DG</c>) vor das gespeicherte Format
    /// gelegt (Store mit „Grafiken ablegen“): <paramref name="graphicsWarning"/> gilt dann auch ohne <c>^GF</c> im Feld. Ein
    /// <c>^XG</c> allein zählt nicht – Bilder mit „im Drucker speichern“ schreiben es auch und waren nie komprimiert.
    /// </param>
    internal static IReadOnlyList<PrintWarning> Check(LabelDocument document, ReadOnlyMemory<byte> bytes, PrinterProfile profile,
        IReadOnlyList<(string Id, long Start, int Length)>? spans, PrintWarning? graphicsWarning = null, bool storedGraphic = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(profile);
        var supported = profile.Notes?.SupportedZplCommands is { } list ? new HashSet<string>(list.Select(Normalize), StringComparer.Ordinal) : null;
        var restrictions = PrinterProfiles.EmulationRestrictions(profile.Id);
        // Fähigkeiten einmal lesen (das Profil leitet sie bei jedem Zugriff aus dem Sprachkatalog ab)
        bool rfid = profile.Rfid, counters = profile.PrinterCounters;
        if (supported is null && restrictions.Count == 0 && rfid && counters && graphicsWarning is null) return [];

        var commands = Commands(bytes);
        var owners = new OwnerIndex(spans);
        var context = new Context(document, commands, owners);
        var result = new List<PrintWarning>();
        // Die Kompression des Etiketts betrifft nur Grafiken der Objekte: ein ^GF in eigenen Befehlen vor bzw. nach dem
        // Etikett oder im Hintergrund hätte Plakette nie komprimiert. Ohne Lage der Felder zählt jedes ^GF. Beim Store mit
        // „Grafiken ablegen“ steht die Grafik des Objekts als ~DG vor dem Format, im Feld nur ihr Abruf (^XG).
        if (graphicsWarning is not null
            && (storedGraphic || commands.Exists(c => c.Name == "^GF" && (spans is null || owners.Find(c.Offset) is not null))))
            result.Add(graphicsWarning);
        for (int i = 0; i < commands.Count; i++)
        {
            var command = commands[i];
            if (Forbidden(command.Name, supported, rfid, counters))
            {
                AddUnique(result, ForbiddenWarning(context, command));
                continue;
            }
            for (int r = 0; r < restrictions.Count; r++)
            {
                var restriction = restrictions[r];
                if (!restriction.Command.Equals(command.Name, StringComparison.Ordinal)) continue;
                if (restriction.Note(context, i) is { } note) AddUnique(result, RestrictionWarning(context, command, restriction, note));
            }
        }
        return result;
    }

    /// <summary>Kennt der Drucker den Befehl nicht – nicht in der Liste oder Befehl einer abgeschalteten Fähigkeit?</summary>
    /// <param name="name">Befehl mit Standardpräfix.</param>
    /// <param name="supported">Befehlsliste des Herstellers; null = keine.</param>
    /// <param name="rfid">Das Profil kann RFID.</param>
    /// <param name="counters">Das Profil kann Druckerzähler und -uhr.</param>
    private static bool Forbidden(string name, HashSet<string>? supported, bool rfid, bool counters)
    {
        if (supported is not null && !supported.Contains(name)) return true;
        // ZPL-Referenz: alle Befehle ^R… betreffen RFID
        if (!rfid && name.StartsWith("^R", StringComparison.Ordinal)) return true;
        return !counters && s_counterCommands.Contains(name);
    }

    private static PrintWarning ForbiddenWarning(Context context, ZplCommand command)
    {
        if (context.Owner(command) is { } item)
            return new PrintWarning(ProfileWarnings.OmittedCode, Format(EmulationStrings.Emulation_Warning_CommandItem, command.Name, Name(item)), item.Id);
        // Eigene Befehle des Benutzers vor bzw. nach dem Etikett gehen vor: Sie können jeden Befehl enthalten
        if ((context.CustomCodeWith(command.Name) ?? SettingOf(command.Name, context.Setup)) is { } setting)
            return new PrintWarning(ProfileWarnings.OmittedCode, Format(EmulationStrings.Emulation_Warning_CommandSetting, command.Name, setting), setting);
        return new PrintWarning(ProfileWarnings.OmittedCode, Format(EmulationStrings.Emulation_Warning_CommandJob, command.Name));
    }

    private static PrintWarning RestrictionWarning(Context context, ZplCommand command, CommandRestriction restriction, string note)
    {
        if (restriction.Setting?.Invoke(context.Setup) is { } setting)
            return new PrintWarning(ProfileWarnings.OmittedCode, Format(EmulationStrings.Emulation_Warning_RestrictionSetting, setting, command.Name, note), setting);
        if (context.Owner(command) is { } item)
            return new PrintWarning(ProfileWarnings.OmittedCode, Format(EmulationStrings.Emulation_Warning_RestrictionItem, Name(item), command.Name, note), item.Id);
        if (context.CustomCodeWith(command.Name) is { } custom)
            return new PrintWarning(ProfileWarnings.OmittedCode, Format(EmulationStrings.Emulation_Warning_RestrictionSetting, custom, command.Name, note), custom);
        return new PrintWarning(ProfileWarnings.OmittedCode, Format(EmulationStrings.Emulation_Warning_RestrictionJob, command.Name, note));
    }

    /// <summary>
    /// Die Einstellung, die ein Befehl außerhalb der Objekte umsetzt (Kopf des Formats, Menge, Stapel); null = keine bestimmte.
    /// Die Befehle schreibt der ZPL-Erzeuger aus diesen Einstellungen (<c>ZplWriter.Job.cs</c>, Kopf und Ende des Formats).
    /// </summary>
    internal static string? SettingOf(string command, LabelSetup setup) => command switch
    {
        "^PR" => "setup.speedIps",
        "~SD" or "^MD" => "setup.darkness",
        "^XB" => "setup.cutter",
        "^MM" => setup.Cutter is not null ? "setup.cutter" : "setup.printMode",
        "^PP" or "~PP" or "^PH" or "~PH" => "setup.print.batch.action",
        "^MN" => "setup.media",
        "^PO" => "setup.rotate180",
        "^LT" => "setup.topShiftMm",
        "^LS" => "setup.leftShiftMm",
        "^PW" => "setup.widthMm",
        "^LL" => "setup.heightMm",
        "^DF" or "^XF" or "^FN" => "setup.print.recall",
        _ => null,
    };

    /// <summary>Name eines Objekts für Meldungen: sein Name, sonst seine Kennung.</summary>
    private static string Name(LabelItem item) => ItemNames.NameOf(item) ?? item.Id ?? "";

    private static void AddUnique(List<PrintWarning> warnings, PrintWarning warning)
    {
        if (!warnings.Contains(warning)) warnings.Add(warning);
    }

    private static string Format(string format, params object?[] args) => string.Format(CultureInfo.CurrentCulture, format, args);

    /// <summary>Ein Befehl aus einer Befehlsliste in der Form der Prüfung (Großbuchstaben, ohne Leerzeichen).</summary>
    internal static string Normalize(string command) => command.Trim().ToUpperInvariant();

    // ================= Zerlegen =================

    /// <summary>
    /// Zerlegt ZPL-Bytes in Befehle (ZPL II Programming Guide: Befehle beginnen mit dem Format-Präfix <c>^</c> bzw. dem
    /// Steuer-Präfix <c>~</c> und haben zwei Zeichen; <c>^A</c> hat nur eins, danach folgt der Name der Schrift, <c>^A@</c>
    /// zwei). Felddaten (<c>^FD</c>, <c>^FV</c>) und Kommentare (<c>^FX</c>) laufen bis zum nächsten Format-Präfix; ein
    /// <c>~</c> darin ist ein Zeichen. Binäre Daten von <c>^GF</c> (Format B/C) und <c>~DY</c> (Format B/C) werden nach ihrer
    /// Längenangabe übersprungen. <c>^CC</c>/<c>~CC</c> bzw. <c>^CT</c>/<c>~CT</c> wechseln das Präfix; die Namen werden mit
    /// den Standardpräfixen gemeldet.
    /// </summary>
    internal static List<ZplCommand> Commands(ReadOnlyMemory<byte> memory)
    {
        var bytes = memory.Span;
        // Höchstens so viele Befehle wie Präfixzeichen: die Liste wird einmal angelegt statt immer wieder vergrößert
        var result = new List<ZplCommand>(bytes.Count((byte)'^') + bytes.Count((byte)'~'));
        // Namen je Präfix und Zeichen nur einmal anlegen (ein großer Auftrag hat Hunderttausende Befehle)
        var names = new Dictionary<long, string>();
        byte caret = (byte)'^', tilde = (byte)'~';
        int i = 0;
        while (i < bytes.Length)
        {
            byte b = bytes[i];
            if (b != caret && b != tilde)
            {
                i++;
                continue;
            }
            char prefix = b == caret ? '^' : '~';
            int start = i;
            int at = i + 1;
            if (at >= bytes.Length) break;
            char first = char.ToUpperInvariant((char)bytes[at]), second = '\0';
            // Ein Zeichen: ^A ohne @ (danach der Name der Schrift) bzw. ein abgebrochener Befehl vor dem nächsten Präfix
            bool single = (first == 'A' && prefix == '^' && (at + 1 >= bytes.Length || bytes[at + 1] != (byte)'@'))
                || at + 1 >= bytes.Length || bytes[at + 1] == caret || bytes[at + 1] == tilde || bytes[at + 1] < 0x21;
            if (single) at += 1;
            else
            {
                second = char.ToUpperInvariant((char)bytes[at + 1]);
                at += 2;
            }
            string name = Name(names, prefix, first, second);
            // Felddaten und Kommentare: bis zum nächsten Format-Präfix
            bool data = name is "^FD" or "^FV" or "^FX";
            int end = at;
            while (end < bytes.Length && bytes[end] != caret && (data || bytes[end] != tilde)) end++;
            // Binäre Daten nach der Längenangabe überspringen
            if (BinaryLength(name, bytes[at..end]) is { } binary && binary.DataStart >= 0)
            {
                // In long: eine Längenangabe nahe bzw. über int.MaxValue (eigene Befehle) liefe sonst über und übersprünge nichts
                long skip = (long)at + binary.DataStart + Math.Min(binary.Length, bytes.Length);
                if (skip > end) end = (int)Math.Min(bytes.Length, skip);
                while (end < bytes.Length && bytes[end] != caret && bytes[end] != tilde) end++;
            }
            // Präfixwechsel: das nächste Zeichen ist das neue Präfix, danach gilt es
            bool caretChange = name is "^CC" or "~CC", tildeChange = name is "^CT" or "~CT";
            if ((caretChange || tildeChange) && at < bytes.Length && bytes[at] is not ((byte)'\r' or (byte)'\n'))
            {
                if (caretChange) caret = bytes[at];
                else tilde = bytes[at];
                end = at + 1;
            }
            result.Add(new ZplCommand(name, start, memory[at..Math.Max(at, Math.Min(end, at + MaxParameterBytes))]));
            i = Math.Max(end, start + 1);
        }
        return result;
    }

    /// <summary>Name eines Befehls aus Präfix und einem bzw. zwei Zeichen (<paramref name="second"/> = <c>\0</c>: eins), je Auftrag einmal angelegt.</summary>
    private static string Name(Dictionary<long, string> names, char prefix, char first, char second)
    {
        long key = ((long)prefix << 32) | ((long)first << 16) | second;
        if (!names.TryGetValue(key, out var name))
        {
            name = second == '\0' ? string.Concat(prefix.ToString(), first.ToString()) : string.Concat(prefix.ToString(), first.ToString(), second.ToString());
            names[key] = name;
        }
        return name;
    }

    /// <summary>
    /// Länge binärer Daten nach den Parametern: <c>^GFa,b,c,d,data</c> mit a = B oder C (b Bytes) und
    /// <c>~DYd:f,b,x,t,w,data</c> mit b = B oder C (t Bytes); null = keine binären Daten. Die Länge ist ein <c>long</c>: eigene
    /// Befehle können eine Angabe über <see cref="int.MaxValue"/> enthalten, der Rest des Auftrags sind dann Binärdaten.
    /// </summary>
    private static (int DataStart, long Length)? BinaryLength(string name, ReadOnlySpan<byte> parameters)
    {
        int formatIndex, lengthIndex, dataIndex;
        if (name == "^GF") (formatIndex, lengthIndex, dataIndex) = (0, 1, 4);
        else if (name == "~DY") (formatIndex, lengthIndex, dataIndex) = (1, 3, 5);
        else return null;
        // Kommas bis zum Beginn der Daten zählen (höchstens 64 Zeichen Kopf); die Felder bleiben Bytes (kein Text je Befehl)
        Span<Range> fields = stackalloc Range[5];
        int count = 0, fieldStart = 0, dataStart = -1;
        for (int k = 0; k < parameters.Length && k < 64; k++)
        {
            if (parameters[k] != (byte)',') continue;
            fields[count++] = fieldStart..k;
            fieldStart = k + 1;
            if (count == dataIndex)
            {
                dataStart = k + 1;
                break;
            }
        }
        if (dataStart < 0 || count <= Math.Max(formatIndex, lengthIndex)) return null;
        var format = parameters[fields[formatIndex]].Trim(" \t\r\n"u8);
        if (format.Length != 1 || (format[0] | 0x20) is not ((byte)'b' or (byte)'c')) return null;
        // Mehr Ziffern als ein long fasst: auf jeden Fall länger als der Auftrag
        var digits = parameters[fields[lengthIndex]].Trim(" \t\r\n"u8);
        if (digits.Length == 0 || digits.ContainsAnyExceptInRange((byte)'0', (byte)'9')) return null;
        if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out long length)) length = long.MaxValue;
        return length > 0 ? (dataStart, length) : null;
    }

    // ================= Zuordnung =================

    /// <summary>Was eine Einschränkung über einen Befehl wissen kann: Dokument, alle Befehle, Objekte der Felder.</summary>
    internal sealed class Context(LabelDocument document, IReadOnlyList<ZplCommand> commands, OwnerIndex owners)
    {
        private Dictionary<string, LabelItem>? _items;
        private HashSet<string>? _before, _after;

        /// <summary>Alle Befehle des Auftrags in Reihenfolge.</summary>
        public IReadOnlyList<ZplCommand> Commands => commands;

        /// <summary>Die Einrichtung des Etiketts.</summary>
        public LabelSetup Setup => document.PrimaryLabel.Setup ?? new LabelSetup();

        /// <summary>Das Objekt, dessen Feld den Befehl enthält; null = Kopf, Ende oder unbekannt.</summary>
        public LabelItem? Owner(ZplCommand command)
        {
            if (owners.Find(command.Offset) is not { } id) return null;
            _items ??= ItemTree.All(document).GroupBy(l => l.Item.Id ?? "", StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().Item, StringComparer.Ordinal);
            return _items.TryGetValue(id, out var item) ? item : null;
        }

        /// <summary>Pfad der eigenen Druckerbefehle vor bzw. nach dem Etikett, die den Befehl enthalten; null = keine.</summary>
        public string? CustomCodeWith(string name)
        {
            if ((_before ??= Names(Setup.ZplBefore)).Contains(name)) return "setup.zplBefore";
            if ((_after ??= Names(Setup.ZplAfter)).Contains(name)) return "setup.zplAfter";
            return null;
        }

        /// <summary>Die Befehle eigener Druckerbefehle (einmal je Prüfung zerlegt); leer = keine bzw. abgeschaltet.</summary>
        private static HashSet<string> Names(CustomCode? code) =>
            code is { Enabled: true } && !string.IsNullOrWhiteSpace(code.Code)
                ? Commands(Encoding.UTF8.GetBytes(code.Code)).Select(c => c.Name).ToHashSet(StringComparer.Ordinal)
                : [];
    }

    /// <summary>Sucht zu einer Lage in den Bytes das Objekt, dessen Feld dort steht.</summary>
    internal sealed class OwnerIndex
    {
        private readonly (string Id, long Start, int Length)[] _spans;

        /// <summary>Legt den Index über die Felder an (in beliebiger Reihenfolge).</summary>
        public OwnerIndex(IReadOnlyList<(string Id, long Start, int Length)>? spans) =>
            _spans = (spans ?? []).Where(s => s.Length > 0).OrderBy(s => s.Start).ToArray();

        /// <summary>Kennung des Objekts an <paramref name="offset"/>; null = keins.</summary>
        public string? Find(long offset)
        {
            int low = 0, high = _spans.Length - 1, found = -1;
            while (low <= high)
            {
                int middle = low + (high - low) / 2;
                if (_spans[middle].Start <= offset)
                {
                    found = middle;
                    low = middle + 1;
                }
                else high = middle - 1;
            }
            return found >= 0 && offset < _spans[found].Start + _spans[found].Length ? _spans[found].Id : null;
        }
    }
}

/// <summary>
/// Eine bekannte Einschränkung eines Befehls, den die Emulation laut Befehlsliste kennt (z. B. feste Maske bei
/// QR-Codes): <see cref="Note"/> liefert die Meldung, wenn sie den Befehl an dieser Stelle betrifft.
/// </summary>
/// <param name="Command">Befehl mit Standardpräfix (z. B. <c>^BQ</c>).</param>
/// <param name="Note">Meldung (übersetzt) für den Befehl mit diesem Index; null = betrifft ihn nicht.</param>
/// <param name="Setting">Betroffene Einstellung (statt des Objekts), z. B. Druckmodus; null = das Objekt des Felds.</param>
internal sealed record CommandRestriction(
    string Command,
    Func<EmulationCommandCheck.Context, int, string?> Note,
    Func<LabelSetup, string>? Setting = null);
