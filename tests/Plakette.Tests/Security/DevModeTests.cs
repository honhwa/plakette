// SPDX-License-Identifier: MIT
#if PLAKETTE_WINDOWS
using Plakette.Platform.Windows;

namespace Plakette.Tests.Security;

/// <summary>SEC-015: DEVMODE aus einer Datei geht nur stimmig und mit gleicher Treiberversion an den Treiber.</summary>
public sealed class DevModeTests
{
    private static byte[] DevMode(int size, int extra, int length, ushort version = 0x0100, bool terminated = true)
    {
        var devMode = new byte[length];
        for (int i = 0; i < 64; i++) devMode[i] = (byte)'A';
        if (terminated) { devMode[20] = 0; devMode[21] = 0; }
        BitConverter.TryWriteBytes(devMode.AsSpan(66, 2), version);
        BitConverter.TryWriteBytes(devMode.AsSpan(68, 2), (ushort)size);
        BitConverter.TryWriteBytes(devMode.AsSpan(70, 2), (ushort)extra);
        return devMode;
    }

    [Fact]
    public void Stimmiger_DEVMODE_wird_angenommen()
    {
        Assert.True(DevModeFields.IsPlausible(DevMode(220, 100, 320)));
        Assert.True(DevModeFields.IsPlausible(DevMode(220, 0, 400)));
    }

    [Fact]
    public void Groessen_die_nicht_zum_Puffer_passen_werden_abgelehnt()
    {
        Assert.False(DevModeFields.IsPlausible(DevMode(220, 4000, 320)));    // dmDriverExtra hinter dem Puffer
        Assert.False(DevModeFields.IsPlausible(DevMode(60000, 0, 320)));     // dmSize zu groß
        Assert.False(DevModeFields.IsPlausible(DevMode(20, 0, 320)));        // dmSize zu klein
        Assert.False(DevModeFields.IsPlausible(DevMode(156, 0, 100)));       // Puffer zu kurz
        Assert.False(DevModeFields.IsPlausible(DevMode(220, 0, 220, terminated: false))); // Gerätename ohne Ende
    }

    [Fact]
    public void Andere_Treiberversion_wird_erkannt()
    {
        Assert.True(DevModeFields.SameDriverVersion(DevMode(220, 0, 220, 0x0401), DevMode(220, 8, 228, 0x0401)));
        Assert.False(DevModeFields.SameDriverVersion(DevMode(220, 0, 220, 0x0401), DevMode(220, 0, 220, 0x0500)));
    }
}
#endif
