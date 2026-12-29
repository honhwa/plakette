// SPDX-License-Identifier: MIT
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Xsl;
using Plakette.Core.Resources;

namespace Plakette.Core.Forms;

/// <summary>
/// Wandelt XML mit XSLT 1.0 um: ohne Skripte, ohne DTD, ohne Nachladen fremder Dateien. Eine Vorlage, die sich endlos selbst
/// aufruft, und extrem tief verschachteltes XML sind ein Fehler: <see cref="XslCompiledTransform"/> selbst hat dafür keine
/// Grenze, und ein Stapelüberlauf beendete das Programm.
/// </summary>
internal static class XmlTransformer
{
    /// <summary>Größte Tiefe der Elemente im XML und im XSLT.</summary>
    public const int MaxDepth = 500;

    /// <summary>Größte Zahl der Klammern, Schritte und Operatoren in einem XPath-Ausdruck.</summary>
    public const int MaxOperators = 300;

    private const string GuardNamespace = "urn:plakette:xslt-guard";

    private static readonly XNamespace s_xsl = "http://www.w3.org/1999/XSL/Transform";

    /// <summary>Das Ergebnis der Umwandlung.</summary>
    /// <exception cref="FormActionException">Zu tief verschachtelt oder endlos.</exception>
    /// <exception cref="XmlException">Kein gültiges XML.</exception>
    /// <exception cref="XsltException">Kein gültiges XSLT.</exception>
    public static string Transform(string source, string xslt, long maxCharacters)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = maxCharacters };
        CheckDepth(source, settings);
        CheckDepth(xslt, settings);
        var transform = new XslCompiledTransform();
        using (var reader = Guarded(xslt, settings).CreateReader())
            transform.Load(reader, new XsltSettings(enableDocumentFunction: false, enableScript: false), null);
        var arguments = new XsltArgumentList();
        arguments.AddExtensionObject(GuardNamespace, new Guard());
        var output = new StringBuilder();
        using (var reader = XmlReader.Create(new StringReader(source), settings))
        using (var writer = XmlWriter.Create(output, transform.OutputSettings))
        {
            try
            {
                transform.Transform(reader, arguments, writer, null);
            }
            catch (XsltException ex) when (ex.InnerException is FormActionException inner)
            {
                throw new FormActionException(inner.Message);
            }
        }
        return output.ToString();
    }

    private static void CheckDepth(string xml, XmlReaderSettings settings)
    {
        using var reader = XmlReader.Create(new StringReader(xml), settings);
        while (reader.Read())
            if (reader.Depth > MaxDepth) throw new FormActionException(FormStrings.Form_Run_XmlTooDeep);
    }

    /// <summary>
    /// Klammern, Schritte und Operatoren eines XPath-Ausdrucks außerhalb von Texten. Jeder davon ist beim Übersetzen eine Ebene
    /// der Rekursion in .NET, auch hintereinander.
    /// </summary>
    private static int Operators(string expression)
    {
        int count = 0;
        char quote = '\0';
        for (int i = 0; i < expression.Length; i++)
        {
            char c = expression[i];
            if (quote != '\0') { if (c == quote) quote = '\0'; }
            else if (c is '"' or '\'') quote = c;
            // and, or, div, mod und Namen: ein neues Wort zählt ebenso
            else if ("([+-*/|=<>".Contains(c, StringComparison.Ordinal) || (char.IsWhiteSpace(c) && i + 1 < expression.Length && char.IsLetter(expression[i + 1]))) count++;
        }
        return count;
    }

    /// <summary>Das XSLT, in dem jede Vorlage zuerst (nach ihren Parametern) den Stapel prüft; die Ausgabe ändert das nicht.</summary>
    private static XDocument Guarded(string xslt, XmlReaderSettings settings)
    {
        XDocument document;
        using (var reader = XmlReader.Create(new StringReader(xslt), settings))
            document = XDocument.Load(reader, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
        foreach (var element in document.Descendants())
            foreach (var attribute in element.Attributes().Where(x => !x.IsNamespaceDeclaration))
            {
                // Im Ausgabe-Element ist nur XPath, was in {…} steht; der übrige Text darf beliebig lang sein
                int count = element.Name.Namespace == s_xsl ? Operators(attribute.Value)
                    : attribute.Value.Split('{').Skip(1).Select(part => Operators(part.Split('}')[0])).DefaultIfEmpty().Max();
                if (count > MaxOperators) throw new FormActionException(FormStrings.Form_Run_XmlTooDeep);
            }
        foreach (var template in document.Descendants(s_xsl + "template").ToList())
        {
            var check = new XElement(s_xsl + "if", new XAttribute(XNamespace.Xmlns + "plakette-guard", GuardNamespace), new XAttribute("test", "plakette-guard:Check()"),
                new XElement(s_xsl + "text"));
            if (template.Elements(s_xsl + "param").LastOrDefault() is { } parameter) parameter.AddAfterSelf(check);
            else template.AddFirst(check);
        }
        return document;
    }

    /// <summary>Wird aus dem XSLT aufgerufen (deshalb öffentlich).</summary>
    public sealed class Guard
    {
        /// <summary>Reicht der Stapel für den nächsten Aufruf? Immer „falsch“, damit nichts ausgegeben wird.</summary>
        public bool Check() => RuntimeHelpers.TryEnsureSufficientExecutionStack() ? false : throw new FormActionException(FormStrings.Form_Run_XmlTooDeep);
    }
}
