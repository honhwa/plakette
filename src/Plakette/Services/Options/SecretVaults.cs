// SPDX-License-Identifier: MIT
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Plakette.Core.Extensibility;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Secrets;

namespace Plakette.Services.Options;

/// <summary>Ergebnis eines Hilfsprogramms (<c>security</c>, <c>secret-tool</c>).</summary>
/// <param name="ExitCode">Exitcode, -1 bei Zeitüberschreitung oder wenn das Programm fehlt.</param>
/// <param name="Output">stdout.</param>
/// <param name="Error">stderr (nur für die Fehlerart, nie mit dem Wert).</param>
internal sealed record ToolResult(int ExitCode, string Output, string Error);

/// <summary>Startet ein Hilfsprogramm ohne Shell; der geheime Wert geht nur über stdin, nie über die Argumente.</summary>
internal delegate ToolResult ToolRunner(string fileName, IReadOnlyList<string> arguments, byte[]? standardInput);

/// <summary>Die Ablagen der geheimen Werte je System (Spezifikation §7.5): DPAPI, Schlüsselbund von macOS, Secret Service unter Linux.</summary>
internal static class SecretStores
{
    /// <summary>Zeitlimit je Aufruf eines Hilfsprogramms.</summary>
    private static readonly TimeSpan ToolTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Die Ablage für dieses System: Windows DPAPI; macOS Schlüsselbund (<c>/usr/bin/security</c>); Linux Secret Service
    /// (<c>secret-tool</c>, wenn es antwortet), sonst – wenn <paramref name="allowUnprotected"/> – eine Datei nur für den
    /// Benutzer mit Warnung, sonst nur im Speicher.
    /// </summary>
    public static ProtectedSecretStore Create(bool allowUnprotected, string? path = null, ToolRunner? runner = null)
    {
        path ??= ProtectedSecretStore.DefaultPath;
        runner ??= RunTool;
        if (OperatingSystem.IsWindows()) return new ProtectedSecretStore(path, new DpapiProtector(), null);
        if (OperatingSystem.IsMacOS() && File.Exists(KeychainVault.Tool)) return new ProtectedSecretStore(path, null, new KeychainVault(runner));
        if (OperatingSystem.IsLinux() && FindTool("secret-tool") is { } tool && SecretToolVault.IsAvailable(tool, runner))
            return new ProtectedSecretStore(path, null, new SecretToolVault(tool, runner));
        return new ProtectedSecretStore(path, null, null, memoryOnly: !allowUnprotected);
    }

    /// <summary>Voller Pfad eines Programms in den Standardordnern oder im PATH, sonst null.</summary>
    internal static string? FindTool(string name)
    {
        foreach (var folder in ToolFolders(Environment.GetEnvironmentVariable("PATH")))
        {
            try
            {
                var candidate = Path.Combine(folder, name);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    /// <summary>
    /// SEC-027: Suchreihenfolge – erst <c>/usr/bin</c> und <c>/bin</c> (dort liegt <c>secret-tool</c>), dann die absoluten
    /// Einträge aus PATH (relative wie „.“ fallen weg), zuletzt <c>/usr/local/bin</c>.
    /// </summary>
    internal static IReadOnlyList<string> ToolFolders(string? path) =>
        new[] { "/usr/bin", "/bin" }
            .Concat((path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(Path.IsPathFullyQualified))
            .Append("/usr/local/bin").Distinct(StringComparer.Ordinal).ToList();

    /// <summary>Startet ein Programm (ohne Shell, Sprache „C“), schreibt stdin und wartet höchstens 10 s.</summary>
    internal static ToolResult RunTool(string fileName, IReadOnlyList<string> arguments, byte[]? standardInput)
    {
        var info = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        info.Environment["LC_ALL"] = "C";
        try
        {
            using var process = Process.Start(info);
            if (process is null) return new ToolResult(-1, "", "");
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (standardInput is not null) process.StandardInput.BaseStream.Write(standardInput);
            process.StandardInput.Close();
            if (!process.WaitForExit(ToolTimeout))
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                return new ToolResult(-1, "", "timeout");
            }
            return new ToolResult(process.ExitCode, output.GetAwaiter().GetResult(), error.GetAwaiter().GetResult());
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return new ToolResult(-1, "", ex.GetType().Name);
        }
    }

    /// <summary>Text als Hex (für <c>security -X</c>).</summary>
    internal static string Hex(byte[] value) => Convert.ToHexString(value);
}

/// <summary>Windows DPAPI für den angemeldeten Benutzer (CryptProtectData mit eigener Entropie, ohne Oberfläche).</summary>
[SupportedOSPlatform("windows")]
internal sealed partial class DpapiProtector : ISecretProtector
{
    private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;
    private static readonly byte[] Entropy = "Plakette.Secrets.v1"u8.ToArray();

    /// <inheritdoc/>
    public SecretProtection Protection => SecretProtection.WindowsDpapi;

    /// <inheritdoc/>
    public byte[] Protect(byte[] plain) => Transform(plain, protect: true);

    /// <inheritdoc/>
    public byte[] Unprotect(byte[] protectedData) => Transform(protectedData, protect: false);

    private static unsafe byte[] Transform(byte[] data, bool protect)
    {
        fixed (byte* input = data)
        fixed (byte* entropy = Entropy)
        {
            var inBlob = new DataBlob { Size = data.Length, Data = (nint)input };
            var entropyBlob = new DataBlob { Size = Entropy.Length, Data = (nint)entropy };
            bool ok = protect
                ? CryptProtectData(ref inBlob, null, ref entropyBlob, 0, 0, CRYPTPROTECT_UI_FORBIDDEN, out var outBlob)
                : CryptUnprotectData(ref inBlob, 0, ref entropyBlob, 0, 0, CRYPTPROTECT_UI_FORBIDDEN, out outBlob);
            if (!ok) throw new CryptographicException(Marshal.GetLastPInvokeError());
            try
            {
                var result = new byte[outBlob.Size];
                Marshal.Copy(outBlob.Data, result, 0, outBlob.Size);
                return result;
            }
            finally
            {
                // Klartext im Puffer des Systems überschreiben, dann freigeben
                if (!protect) new Span<byte>((void*)outBlob.Data, outBlob.Size).Clear();
                LocalFree(outBlob.Data);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public nint Data;
    }

    [LibraryImport("crypt32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(ref DataBlob dataIn, string? description, ref DataBlob entropy, nint reserved, nint prompt, int flags, out DataBlob dataOut);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(ref DataBlob dataIn, nint description, ref DataBlob entropy, nint reserved, nint prompt, int flags, out DataBlob dataOut);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint memory);
}

/// <summary>
/// Schlüsselbund von macOS über <c>/usr/bin/security</c>. Schreiben im interaktiven Modus (<c>security -i</c>, Befehl
/// über stdin), damit der Wert nie in den Argumenten steht (die jeder Prozess des Rechners sehen kann); als Hex
/// (<c>-X</c>), damit kein Zeichen falsch gelesen wird.
/// </summary>
internal sealed class KeychainVault(ToolRunner runner) : ISecretVault
{
    /// <summary>Das Programm.</summary>
    public const string Tool = "/usr/bin/security";

    /// <inheritdoc/>
    public SecretProtection Protection => SecretProtection.MacKeychain;

    /// <inheritdoc/>
    public void Write(string account, byte[] value)
    {
        var command = Encoding.ASCII.GetBytes(
            $"add-generic-password -U -a \"{account}\" -s \"{ProtectedSecretStore.ServiceName}\" -l \"Plakette {account}\" -X {SecretStores.Hex(value)}\n");
        try
        {
            var result = runner(Tool, ["-i"], command);
            if (result.ExitCode != 0 || result.Error.Contains("error", StringComparison.OrdinalIgnoreCase))
                throw new SecretStoreException(string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Secrets_VaultFailed, ExitText(result)));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(command);
        }
    }

    /// <inheritdoc/>
    public byte[]? Read(string account)
    {
        var result = runner(Tool, ["find-generic-password", "-a", account, "-s", ProtectedSecretStore.ServiceName, "-w"], null);
        if (result.ExitCode == 44) return null; // errSecItemNotFound
        if (result.ExitCode != 0)
            throw new SecretStoreException(string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Secrets_VaultFailed, ExitText(result)));
        return Encoding.ASCII.GetBytes(result.Output.Trim());
    }

    /// <inheritdoc/>
    public void Delete(string account) =>
        runner(Tool, ["delete-generic-password", "-a", account, "-s", ProtectedSecretStore.ServiceName], null);

    internal static string ExitText(ToolResult result) => result.ExitCode.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Secret Service der Linux-Sitzung (GNOME Keyring, KWallet …) über <c>secret-tool</c> aus libsecret. Der Wert geht über
/// stdin, nie über die Argumente.
/// </summary>
internal sealed class SecretToolVault(string tool, ToolRunner runner) : ISecretVault
{
    /// <inheritdoc/>
    public SecretProtection Protection => SecretProtection.LinuxSecretService;

    /// <summary>Antwortet der Secret Service? (Ohne D-Bus-Sitzung oder ohne Schlüsselbund meldet secret-tool einen Fehler auf stderr.)</summary>
    public static bool IsAvailable(string tool, ToolRunner runner)
    {
        var result = runner(tool, ["lookup", "application", ProtectedSecretStore.ServiceName, "account", "plakette/probe"], null);
        return result.ExitCode is 0 or 1 && result.Error.Trim().Length == 0;
    }

    /// <inheritdoc/>
    public void Write(string account, byte[] value)
    {
        var result = runner(tool, ["store", "--label", "Plakette " + account, "application", ProtectedSecretStore.ServiceName, "account", account], value);
        if (result.ExitCode != 0)
            throw new SecretStoreException(string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Secrets_VaultFailed, KeychainVault.ExitText(result)));
    }

    /// <inheritdoc/>
    public byte[]? Read(string account)
    {
        var result = runner(tool, ["lookup", "application", ProtectedSecretStore.ServiceName, "account", account], null);
        if (result.ExitCode == 1 && result.Error.Trim().Length == 0) return null;
        if (result.ExitCode != 0)
            throw new SecretStoreException(string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Secrets_VaultFailed, KeychainVault.ExitText(result)));
        return Encoding.ASCII.GetBytes(result.Output.Trim());
    }

    /// <inheritdoc/>
    public void Delete(string account) =>
        runner(tool, ["clear", "application", ProtectedSecretStore.ServiceName, "account", account], null);
}

/// <summary>Erzeugt die Ablage erst beim ersten Zugriff (unter Linux kostet die Prüfung des Secret Service einen Prozessstart).</summary>
internal sealed class LazySecretStore(Func<ProtectedSecretStore> create) : IModuleSecretStore
{
    private readonly Lazy<ProtectedSecretStore> _store = new(create);

    /// <summary>Die eigentliche Ablage.</summary>
    public ProtectedSecretStore Store => _store.Value;

    /// <inheritdoc/>
    public SecretValue? Get(string moduleId, string key) => Store.Get(moduleId, key);

    /// <inheritdoc/>
    public void Set(string moduleId, string key, ReadOnlySpan<char> value) => Store.Set(moduleId, key, value);

    /// <inheritdoc/>
    public void Remove(string moduleId, string key) => Store.Remove(moduleId, key);

    /// <inheritdoc/>
    public bool Contains(string moduleId, string key) => Store.Contains(moduleId, key);
}
