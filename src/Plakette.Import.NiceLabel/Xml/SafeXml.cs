// SPDX-License-Identifier: MIT
using System.Xml;
using System.Xml.Linq;

namespace Plakette.Import.NiceLabel.Xml;

/// <summary>Lädt XML sicher: keine DTD, kein externer Resolver (kein XXE), Grenzen für Tiefe und Größe.</summary>
internal static class SafeXml
{
    /// <summary>Lädt ein Dokument aus Bytes (BOM wird erkannt).</summary>
    internal static XDocument Load(byte[] bytes, ImportLimits limits, string entryName, CancellationToken ct)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = limits.MaxXmlCharacters,
            MaxCharactersFromEntities = 0,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            CloseInput = true,
        };
        try
        {
            // Erster Durchlauf: Tiefe prüfen, bevor ein Baum entsteht.
            using (var scan = XmlReader.Create(new MemoryStream(bytes, writable: false), settings))
            {
                var n = 0;
                while (scan.Read())
                {
                    if (scan.Depth > limits.MaxXmlDepth)
                        throw new ImportAbortException(ImportFailure.LimitExceeded,
                            $"XML in „{entryName}“ ist zu tief verschachtelt (mehr als {limits.MaxXmlDepth} Ebenen).");
                    if ((++n & 0xFFF) == 0) ct.ThrowIfCancellationRequested();
                }
            }
            using var reader = XmlReader.Create(new MemoryStream(bytes, writable: false), settings);
            return XDocument.Load(reader, LoadOptions.None);
        }
        catch (XmlException ex) when (ex.Message.Contains("DTD", StringComparison.OrdinalIgnoreCase))
        {
            throw new ImportAbortException(ImportFailure.Unsafe, $"„{entryName}“ enthält eine DTD; das ist nicht zulässig.");
        }
        catch (XmlException ex) when (ex.Message.Contains("MaxCharacters", StringComparison.Ordinal))
        {
            throw new ImportAbortException(ImportFailure.LimitExceeded, $"„{entryName}“ ist zu groß (Zeichengrenze).");
        }
        catch (XmlException ex)
        {
            throw new ImportAbortException(ImportFailure.Corrupt, $"„{entryName}“ ist kein gültiges XML (Zeile {ex.LineNumber}).");
        }
    }
}
