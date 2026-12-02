// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using Plakette.Core.Rendering.Images;

namespace Plakette.Tests.Security;

/// <summary>SEC-023: Eine kleine PSD-Datei mit riesigem Kopf legt keine großen Kanäle an, bevor die Daten geprüft sind.</summary>
public sealed class PsdLimitTests
{
    private static byte[] Header(int size, int compression, int extra)
    {
        var data = new byte[26 + 4 + 4 + 4 + 2 + extra];
        "8BPS"u8.CopyTo(data);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(12), 3);          // Kanäle
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(14), (uint)size);  // Höhe
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(18), (uint)size);  // Breite
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(22), 8);           // Tiefe
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(24), 3);           // RGB
        // Farbtabelle, Ressourcen, Ebenen: je Länge 0
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(38), (ushort)compression);
        return data;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void ZIP_Daten_die_den_Kopf_nicht_fuellen_koennen_sind_beschaedigt_ohne_grosse_Puffer(int compression)
    {
        var data = Header(7000, compression, 16);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<ImageDecodeException>(() => LabelImages.Read(data, "bild.psd"));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 32L * 1024 * 1024, "zu viel Speicher angelegt");
    }

    [Fact]
    public void PackBits_Daten_die_den_Kopf_nicht_fuellen_koennen_sind_beschaedigt_ohne_grosse_Puffer()
    {
        // Längen je Zeile (3 Kanäle × 7000 Zeilen × 2 Byte), jede 1 – viel zu wenig für 7000 Bytes je Zeile
        int rows = 3 * 7000;
        var data = Header(7000, 1, rows * 2 + rows);
        for (int i = 0; i < rows; i++) BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(40 + i * 2), 1);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<ImageDecodeException>(() => LabelImages.Read(data, "bild.psd"));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 32L * 1024 * 1024, "zu viel Speicher angelegt");
    }

    [Fact]
    public void Grenze_aller_Kanaele_ist_256_MiB()
    {
        Assert.Equal(256L * 1024 * 1024, PsdDecoder.MaxPlaneBytes);
    }
}
