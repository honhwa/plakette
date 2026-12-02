// SPDX-License-Identifier: MIT
namespace Plakette.Tests.TestSupport;

/// <summary>Test, der Linux voraussetzt (z. B. <c>$XDG_RUNTIME_DIR</c>, Unix-Dateirechte, Besitzer); anderswo übersprungen.</summary>
public sealed class LinuxFactAttribute : FactAttribute
{
    public LinuxFactAttribute()
    {
        if (!OperatingSystem.IsLinux()) Skip = "Nur unter Linux.";
    }
}
