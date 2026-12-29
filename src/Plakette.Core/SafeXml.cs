// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Plakette.Core.Resources;

namespace Plakette.Core;

/// <summary>
/// Liest XML aus fremden Dateien mit begrenzter Tiefe. Die Tiefe steht fest, bevor ein Baum entsteht: Der Aufwand dafür wächst mit
/// ihrem Quadrat (wenige hundert KB rechneten sonst minutenlang) und lässt sich nicht abbrechen.
/// </summary>
internal static class SafeXml
{
    /// <summary>So viele Elemente dürfen ineinander stehen.</summary>
    public const int MaxDepth = 500;

    /// <summary>Liest den Text als Baum.</summary>
    /// <exception cref="XmlException">Kein gültiges XML oder zu tief verschachtelt.</exception>
    public static XDocument Load(string xml, XmlReaderSettings settings)
    {
        using (var probe = XmlReader.Create(new StringReader(xml), settings))
        {
            while (probe.Read())
                if (probe.Depth > MaxDepth) throw new XmlException(string.Format(CultureInfo.CurrentCulture, DataStrings.Data_XmlTooDeep, MaxDepth));
        }
        using var reader = XmlReader.Create(new StringReader(xml), settings);
        return XDocument.Load(reader);
    }
}
