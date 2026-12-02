// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Plakette.Core.Model;

namespace Plakette.Core.Forms;

/// <summary>Ein Rechteck in geräteunabhängigen Pixeln.</summary>
/// <param name="X">Linke Kante.</param>
/// <param name="Y">Obere Kante.</param>
/// <param name="Width">Breite.</param>
/// <param name="Height">Höhe.</param>
public readonly record struct FormRect(double X, double Y, double Width, double Height)
{
    /// <summary>Rechte Kante.</summary>
    public double Right => X + Width;

    /// <summary>Untere Kante.</summary>
    public double Bottom => Y + Height;
}

/// <summary>
/// Lage der Objekte zur Laufzeit (Kapitel 14 FO-147, FO-151 … FO-153): feste Lage, relativ zum Formular oder zu einem anderen
/// Objekt, mit Bezugskante, Abstand und Ankerpunkt; Wachsen mit dem Fenster. Kreise und fehlende Bezüge fallen auf die feste
/// Lage zurück (die Prüfung meldet sie).
/// </summary>
public static class FormLayout
{
    /// <summary>
    /// Die Rechtecke aller Objekte einer Ebene (Formular bzw. Gruppe) bei der Fenstergröße
    /// <paramref name="width"/> × <paramref name="height"/>; Entwurfsgröße aus den Einstellungen des Formulars.
    /// </summary>
    public static Dictionary<string, FormRect> Arrange(IReadOnlyList<FormObject> objects, double designWidth, double designHeight, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(objects);
        var result = new Dictionary<string, FormRect>(StringComparer.OrdinalIgnoreCase);
        var byId = objects.Where(o => o is not null).GroupBy(o => o.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        double dx = width - designWidth, dy = height - designHeight;

        FormRect Place(FormObject obj)
        {
            if (result.TryGetValue(obj.Id, out var done)) return done;
            double w = Math.Max(1, FormAccess.ToDouble(obj.Get("width"), 1));
            double h = Math.Max(1, FormAccess.ToDouble(obj.Get("height"), 1));
            if (FormAccess.IsTrue(obj.Get("growHorizontal"))) w = Math.Max(1, w + dx);
            if (FormAccess.IsTrue(obj.Get("growVertical"))) h = Math.Max(1, h + dy);
            double left = FormAccess.ToDouble(obj.Get("left"));
            double top = FormAccess.ToDouble(obj.Get("top"));
            visiting.Add(obj.Id);
            var (ax, ay) = Fractions(obj.Get("anchor"));
            double x = Axis(obj, "X", left, w, width, ax, r => (r.X, r.Right));
            double y = Axis(obj, "Y", top, h, height, ay, r => (r.Y, r.Bottom));
            visiting.Remove(obj.Id);
            var rect = new FormRect(x, y, w, h);
            result[obj.Id] = rect;
            return rect;
        }

        double Axis(FormObject obj, string axis, double fixedValue, double size, double container, double fraction, Func<FormRect, (double Start, double End)> edges)
        {
            string mode = obj.Get("position" + axis);
            string edge = obj.Get("position" + axis + "Edge");
            double offset = FormAccess.ToDouble(obj.Get("position" + axis + "Offset"));
            if (mode == "fixed" || edge == "none") return fixedValue;
            bool far = edge is "right" or "bottom";
            double anchor;
            if (mode == "form") anchor = (far ? container : 0) + offset;
            else
            {
                string reference = obj.Get("position" + axis + "Object");
                if (!byId.TryGetValue(reference, out var other) || visiting.Contains(other.Id)) return fixedValue;
                var (start, end) = edges(Place(other));
                anchor = (far ? end : start) + offset;
            }
            return anchor - fraction * size;
        }

        foreach (var obj in byId.Values) Place(obj);
        return result;
    }

    /// <summary>Der Anteil der Breite bzw. Höhe, an dem der Ankerpunkt liegt (links/oben 0, Mitte 0,5, rechts/unten 1).</summary>
    public static (double X, double Y) Fractions(string anchor) => anchor switch
    {
        "top" => (0.5, 0),
        "topRight" => (1, 0),
        "left" => (0, 0.5),
        "center" => (0.5, 0.5),
        "right" => (1, 0.5),
        "bottomLeft" => (0, 1),
        "bottom" => (0.5, 1),
        "bottomRight" => (1, 1),
        _ => (0, 0),
    };

    /// <summary>Die Rechtecke eines Formulars bei einer Fenstergröße.</summary>
    public static Dictionary<string, FormRect> Arrange(FormDefinition form, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(form);
        return Arrange(form.Objects ?? [], FormAccess.ToDouble(form.Get("width"), 800), FormAccess.ToDouble(form.Get("height"), 600), width, height);
    }
}

/// <summary>Kennwörter eines Formulars (FO-100, FO-101): nur als gesalzener Hash (PBKDF2-SHA256), nie im Klartext.</summary>
public static class FormPasswords
{
    /// <summary>Wiederholungen für neue Kennwörter (SEC-034: 600 000; ältere Hashes nennen ihre Zahl selbst).</summary>
    internal const int Iterations = 600_000;

    /// <summary>Hash eines Kennworts: <c>pbkdf2-sha256$Runden$Salz$Hash</c> (Base64).</summary>
    public static string Hash(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, 32);
        return string.Create(CultureInfo.InvariantCulture, $"pbkdf2-sha256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}");
    }

    /// <summary>Passt das Kennwort zum Hash? Ein leerer Hash bedeutet „kein Kennwort“ (immer wahr).</summary>
    public static bool Verify(string? password, string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return true;
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2-sha256" || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var rounds)
            || rounds is < Library.DocumentProtector.MinIterations or > Library.DocumentProtector.MaxIterations) return false;
        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            // SEC-034: immer 32 Byte – eine Länge aus der Datei würde PBKDF2 beliebig oft wiederholen lassen
            if (salt.Length < 8 || expected.Length != 32) return false;
            var actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password ?? ""), salt, rounds, HashAlgorithmName.SHA256, 32);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Darf das Formular im Designer bearbeitet werden (kein Kennwort, nicht gesperrt bzw. entsperrt)?</summary>
    public static bool CanEdit(FormDefinition form) => !FormAccess.IsTrue(form.Get("locked")) && form.Get("passwordHash").Length == 0;
}

/// <summary>Modifizierer eines Tastenkürzels einer Schaltfläche.</summary>
[Flags]
public enum FormModifiers
{
    /// <summary>Keiner.</summary>
    None = 0,
    /// <summary>Strg (unter macOS die Befehlstaste).</summary>
    Control = 1,
    /// <summary>Alt.</summary>
    Alt = 2,
    /// <summary>Umschalt.</summary>
    Shift = 4,
}

/// <summary>Tastenkürzel einer Schaltfläche (FO-163, FO-316) als Text, z. B. „F5“, „Strg+P“, „Alt+Umschalt+D“.</summary>
public static class FormShortcuts
{
    private static readonly HashSet<string> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Enter", "Escape", "Space", "Tab", "Delete", "Insert", "Home", "End", "PageUp", "PageDown", "Up", "Down", "Left", "Right", "Back",
    };

    /// <summary>Zerlegt das Kürzel in Taste (Name wie <c>F5</c>, <c>P</c>, <c>D1</c>) und Modifizierer; false, wenn es keins ist.</summary>
    public static bool TryParse(string? text, out string key, out FormModifiers modifiers)
    {
        key = "";
        modifiers = FormModifiers.None;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Any(p => p.Length == 0)) return false;
        foreach (var part in parts[..^1])
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "strg" or "control" or "cmd": modifiers |= FormModifiers.Control; break;
                case "alt": modifiers |= FormModifiers.Alt; break;
                case "shift" or "umschalt": modifiers |= FormModifiers.Shift; break;
                default: return false;
            }
        }
        string last = parts[^1];
        if (last.Length == 1 && char.IsAsciiLetterOrDigit(last[0]))
        {
            key = char.IsAsciiDigit(last[0]) ? "D" + last : last.ToUpperInvariant();
            return true;
        }
        if (last.Length is >= 2 and <= 3 && (last[0] is 'F' or 'f') && int.TryParse(last[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var f) && f is >= 1 and <= 24)
        {
            key = "F" + f.ToString(CultureInfo.InvariantCulture);
            return true;
        }
        if (NamedKeys.TryGetValue(last, out var named))
        {
            key = named;
            return true;
        }
        return false;
    }
}
