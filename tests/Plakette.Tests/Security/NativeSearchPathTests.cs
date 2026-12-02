// SPDX-License-Identifier: MIT
using System.Reflection;
using System.Runtime.InteropServices;

namespace Plakette.Tests.Security;

/// <summary>SEC-025: Native Bibliotheken nur aus dem Programmordner und System32, nie aus dem Arbeitsordner.</summary>
public sealed class NativeSearchPathTests
{
    public static TheoryData<string> Assemblies => new()
    {
        typeof(Plakette.Core.Model.LabelDocument).Assembly.GetName().Name!,
        typeof(Plakette.Platform.Linux.LinuxPlatform).Assembly.GetName().Name!,
        typeof(Plakette.Platform.MacOS.MacOSPlatform).Assembly.GetName().Name!,
        typeof(Plakette.UI.Forms.FormView).Assembly.GetName().Name!,
#if PLAKETTE_WINDOWS
        typeof(Plakette.Platform.Windows.WindowsPlatform).Assembly.GetName().Name!,
#endif
    };

    [Theory]
    [MemberData(nameof(Assemblies))]
    public void Suchpfad_nur_Programmordner_und_System32(string name)
    {
        var assembly = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == name);
        var attribute = assembly.GetCustomAttribute<DefaultDllImportSearchPathsAttribute>();
        Assert.NotNull(attribute);
        Assert.Equal(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32, attribute.Paths);
    }
}
