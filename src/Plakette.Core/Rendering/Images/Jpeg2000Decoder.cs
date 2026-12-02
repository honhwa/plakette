// SPDX-License-Identifier: MIT
using CoreJ2K;
using CoreJ2K.Configuration;

namespace Plakette.Core.Rendering.Images;

/// <summary>
/// JPEG 2000 (JP2-Datei oder reiner Codestream J2K/JPC) mit CoreJ2K: Graustufen, Graustufen mit Alpha, RGB und RGBA in
/// voller Auflösung; Farbräume (sYCC, Paletten) rechnet CoreJ2K um. Die Grenzen des Dekoders (Pixel, Speicher) sind auf
/// <see cref="ImageLimits"/> gesetzt.
/// </summary>
internal static class Jpeg2000Decoder
{
    public static DecodedImage Decode(byte[] data)
    {
        var configuration = new J2KDecoderConfiguration()
            .WithHighestResolution()
            .WithColorSpace(true)
            .WithLimits(DecoderLimits.Default.WithMaxPixels(ImageLimits.MaxSourcePixels).WithMaxMemoryBytes(1024L * 1024 * 1024));
        CoreJ2K.Util.InterleavedImage image;
        try
        {
            image = J2kImage.FromBytes(data, configuration);
        }
        catch (DecoderLimitException ex)
        {
            throw new ImageDecodeException(string.Format(System.Globalization.CultureInfo.CurrentCulture, Resources.ImageStrings.Image_Error_TooLargeToDecode,
                ImageLimits.MaxSourcePixels / 1_000_000), ex);
        }
        using (image)
        {
            int width = image.Width, height = image.Height, components = image.NumberOfComponents;
            ImageLimits.CheckPixels(width, height);
            if (components < 1) throw ImageDecodeException.Damaged();
            bool alpha = components is 2 or >= 4;
            using var buffer = new PixelBuffer(width, height, alpha);
            var pixels = buffer.Pixels;
            var samples = new int[checked(width * height)];
            // Kanäle: Grau (+ Alpha) oder R, G, B (+ Alpha); weitere Kanäle zählen nicht
            int[] targets = components switch
            {
                1 => [0],
                2 => [0, 3],
                3 => [2, 1, 0],
                _ => [2, 1, 0, 3],
            };
            for (int c = 0; c < targets.Length; c++)
            {
                image.CopyComponentTo(c, samples);
                int bits = Math.Clamp(image.GetBitDepth(c), 1, 31);
                long max = (1L << bits) - 1;
                for (int y = 0; y < height; y++)
                {
                    int o = y * buffer.RowBytes;
                    for (int x = 0; x < width; x++, o += 4)
                    {
                        long v = Math.Clamp(samples[y * width + x], 0, max);
                        byte value = (byte)(v * 255 / max);
                        if (components <= 2 && c == 0)
                        {
                            pixels[o] = pixels[o + 1] = pixels[o + 2] = value;
                            if (!alpha) pixels[o + 3] = 255;
                        }
                        else
                        {
                            pixels[o + targets[c]] = value;
                            if (!alpha && c == 0) pixels[o + 3] = 255;
                        }
                    }
                }
            }
            if (alpha && targets.Length == 1) throw ImageDecodeException.Damaged();
            return buffer.ToImage(ImageFormat.Jpeg2000, null, null);
        }
    }
}
