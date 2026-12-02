// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;

namespace Plakette.Core.Printing.Languages;

/// <summary>
/// Sammelt die Bytes eines Auftrags in einer Druckersprache (Befehle in ASCII, Grafikdaten roh) und meldet das
/// Überschreiten der Obergrenze als <see cref="ZplException"/>, bevor sie überschritten ist.
/// </summary>
internal sealed class LanguageOutput(long maxBytes)
{
    private readonly MemoryStream _stream = new();

    /// <summary>Bisher gesammelte Bytes.</summary>
    public long Length => _stream.Length;

    /// <summary>Hängt Bytes an.</summary>
    public void Append(ReadOnlySpan<byte> bytes)
    {
        if (_stream.Length + bytes.Length > maxBytes)
        {
            string megabytes = (maxBytes / (1024.0 * 1024)).ToString("0.###", CultureInfo.CurrentCulture);
            throw ZplException.General(string.Format(CultureInfo.CurrentCulture, PrintStrings.Print_Zpl_JobTooLarge, megabytes));
        }
        _stream.Write(bytes);
    }

    /// <summary>Hängt einen Befehl in ASCII an (Zeichen außerhalb von ASCII werden „?“; Befehle enthalten keine).</summary>
    public void Ascii(string text) => Append(Encoding.ASCII.GetBytes(text));

    /// <summary>Hängt einen Befehl in invarianter Schreibweise an.</summary>
    public void Line(FormattableString text) => Ascii(FormattableString.Invariant(text));

    /// <summary>Alle Bytes.</summary>
    public byte[] ToArray() => _stream.ToArray();
}
