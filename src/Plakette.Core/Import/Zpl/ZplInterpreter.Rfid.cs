// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;

namespace Plakette.Core.Import.Zpl;

// RFID: ^RF (Daten schreiben), ^RS (Einrichtung), ^RW (Leistung), ^RB (EPC-Aufbau), ^RZ (Passwörter), ^RR (Versuche), ^RL (Sperren)
internal sealed partial class ZplInterpreter
{
    /// <summary>Das RFID-Objekt des Formats (eins je Etikett, wie ein Tag je Etikett).</summary>
    private RfidTagItem Tag()
    {
        var f = _format!;
        return f.Rfid ??= new RfidTagItem();
    }

    /// <summary><c>^RFo,f,b,n,m</c> mit <c>^FD</c>: ein Datenfeld des Tags.</summary>
    private void RfidField(Field field)
    {
        var command = field.Rfid!;
        string location = Location(field.Line, command.Display);
        var p = command.Split();
        char operation = Upper(p, 0) ?? 'W';
        if (operation is 'R' or 'S' or 'P')
        {
            // Lesen und Drucken braucht den Wert vom Tag am Drucker – im Modell über „aus Tag lesen“ am Textobjekt
            Add(ImportOutcome.Missing, "rfid.read", location, null, command.Display + operation);
            return;
        }
        var tag = Tag();
        var dataField = new RfidDataField
        {
            DataType = (Upper(p, 1) ?? 'H') switch
            {
                'A' => RfidDataType.Ascii,
                'E' => RfidDataType.Epc,
                _ => RfidDataType.Hex,
            },
            StartBlock = (int)Math.Clamp(ZplGraphics.Number(p.Length > 2 ? p[2] : null) ?? 0, 0, 65_535),
            Bank = (p.Length > 4 ? p[4].Trim().ToUpperInvariant() : "") switch
            {
                "A" or "0" => RfidBank.Reserved,
                "2" => RfidBank.Tid,
                "3" => RfidBank.User,
                _ => RfidBank.Epc,
            },
            Data = Content(field, Decode(field), out _),
        };
        if (operation == 'L')
        {
            dataField.Lock = RfidLockAction.Lock;
            Add(ImportOutcome.Approximated, "rfid.lock", location);
        }
        if (operation == 'E') Add(ImportOutcome.Approximated, "rfid.epc", location);
        tag.Fields.Add(dataField);
        Add(ImportOutcome.Taken, "rfid", location, tag.Id, dataField.Bank.ToString());
    }

    /// <summary>Einstellungen des Tags auf Formatebene.</summary>
    private void RfidSetting(ZplCommand command)
    {
        string location = Location(command.Line, command.Display);
        var p = command.Split();
        var tag = Tag();
        switch (command.Name)
        {
            case "RS":
                if (p.Length > 0 && p[0].Trim().Length > 0) tag.TagType = p[0].Trim();
                if (p.Length > 1 && p[1].Trim().Length > 0)
                {
                    string position = p[1].Trim().ToUpperInvariant();
                    // F/B + Abstand in mm (vom Anfang bzw. vom Ende), sonst Punkte vom Etikettanfang
                    if (position.Length > 1 && position[0] is 'F' or 'B'
                        && double.TryParse(position[1..], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double mm))
                    {
                        tag.ProgramPositionMm = position[0] == 'F' ? mm : -mm;
                    }
                    else if (ZplGraphics.Number(position) is { } dots) tag.ProgramPositionMm = Mm((int)Math.Min(dots, 32_000));
                }
                if (ZplGraphics.Number(p.Length > 3 ? p[3] : null) is { } tries) tag.MaxBadTags = (int)Math.Clamp(tries, 1, 10);
                Add(ImportOutcome.Taken, "rfid.setup", location, tag.Id, command.Display);
                break;
            case "RW":
                if (ZplGraphics.Number(p.Length > 0 ? p[0] : null) is { } read) tag.ReadPower = (int)Math.Clamp(read, 0, 30);
                if (ZplGraphics.Number(p.Length > 1 ? p[1] : null) is { } write) tag.WritePower = (int)Math.Clamp(write, 0, 30);
                if (p.Length > 2 && p[2].Trim().Length > 0) tag.Antenna = p[2].Trim();
                Add(ImportOutcome.Taken, "rfid.setup", location, tag.Id, command.Display);
                break;
            case "RR":
                if (ZplGraphics.Number(p.Length > 0 ? p[0] : null) is { } retries) tag.Retries = (int)Math.Clamp(retries, 0, 10);
                Add(ImportOutcome.Taken, "rfid.setup", location, tag.Id, command.Display);
                break;
            case "RZ":
            {
                // ^RZp,m,l: Passwort (Daten des Tags, keine Zugangsdaten des Benutzers), Speicher K = Kill, A = Zugang
                string password = p.Length > 0 ? p[0].Trim() : "";
                if (password.Length > 0)
                {
                    if (Upper(p, 1) == 'K') tag.KillPassword = password;
                    else tag.AccessPassword = password;
                }
                Add(ImportOutcome.Taken, "rfid.setup", location, tag.Id, command.Display);
                break;
            }
            default:
                // ^RB (EPC-Aufbau) und ^RL (Sperren) haben im Modell kein eigenes Feld
                Add(ImportOutcome.Approximated, "rfid.unsupported", location, tag.Id, command.Display);
                break;
        }
    }
}
