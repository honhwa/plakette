// SPDX-License-Identifier: MIT
using System.Text;

namespace Plakette.Import.NiceLabel.Xml;

/// <summary>Erkennt Bildformate eingebetteter Dateien an den ersten Bytes.</summary>
internal static class FileSignature
{
    /// <summary>Kurzname des Formats oder null.</summary>
    internal static string? Detect(ReadOnlySpan<byte> d)
    {
        if (d.Length < 4) return null;
        if (d[0] == 0x89 && d[1] == 0x50 && d[2] == 0x4E && d[3] == 0x47) return "png";
        if (d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF) return "jpeg";
        if (d[0] == 0x47 && d[1] == 0x49 && d[2] == 0x46 && d[3] == 0x38) return "gif";
        if (d[0] == 0x42 && d[1] == 0x4D) return "bmp";
        if ((d[0] == 0x49 && d[1] == 0x49 && d[2] == 0x2A && d[3] == 0) || (d[0] == 0x4D && d[1] == 0x4D && d[2] == 0 && d[3] == 0x2A)) return "tiff";
        if (d[0] == 0xD7 && d[1] == 0xCD && d[2] == 0xC6 && d[3] == 0x9A) return "wmf";
        if ((d[0] == 1 || d[0] == 2) && d[1] == 0 && d[2] == 9 && d[3] == 0) return "wmf";
        if (d.Length >= 44 && d[0] == 1 && d[1] == 0 && d[2] == 0 && d[3] == 0 && d[40] == 0x20 && d[41] == 0x45 && d[42] == 0x4D && d[43] == 0x46) return "emf";
        if (d[0] == 0x25 && d[1] == 0x50 && d[2] == 0x44 && d[3] == 0x46) return "pdf";
        if (d[0] == 0 && d[1] == 0 && d[2] == 1 && d[3] == 0) return "ico";
        if (d[0] == 0x38 && d[1] == 0x42 && d[2] == 0x50 && d[3] == 0x53) return "psd";
        if (d[0] == 0x0A && d[1] <= 5 && d[2] == 1) return "pcx";
        var head = Encoding.UTF8.GetString(d[..Math.Min(d.Length, 512)]);
        if (head.Contains("<svg", StringComparison.OrdinalIgnoreCase)) return "svg";
        return null;
    }
}
