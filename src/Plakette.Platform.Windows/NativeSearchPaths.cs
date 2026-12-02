// SPDX-License-Identifier: MIT
using System.Runtime.InteropServices;

// SEC-025: Native Bibliotheken nur aus dem Programmordner und System32 laden – nie aus dem Arbeitsordner (beim Doppelklick
// auf ein Dokument wäre das dessen Ordner) oder aus PATH
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
