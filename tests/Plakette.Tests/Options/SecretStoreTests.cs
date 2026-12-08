// SPDX-License-Identifier: MIT
using System.Security.Cryptography;
using System.Text;
using Plakette.Core.Settings.Secrets;
using Plakette.Services.Options;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Options;

/// <summary>B18: dauerhafte, vom System geschützte Ablage der geheimen Werte (Spezifikation §7.5).</summary>
public sealed class SecretStoreTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private string FilePath => _temp.File("geheimnisse.json");

    public void Dispose() => _temp.Dispose();

    private static string Read(ProtectedSecretStore store, string module, string key)
    {
        using var value = store.Get(module, key);
        Assert.NotNull(value);
        return value.Use(span => span.ToString());
    }

    /// <summary>Verschlüsselung zum Testen: kehrt die Bytes um und hängt eine Kennung an.</summary>
    private sealed class FakeProtector : ISecretProtector
    {
        public SecretProtection Protection => SecretProtection.WindowsDpapi;

        public byte[] Protect(byte[] plain) => [0x42, .. plain.Reverse()];

        public byte[] Unprotect(byte[] protectedData) =>
            protectedData.Length > 0 && protectedData[0] == 0x42 ? protectedData[1..].Reverse().ToArray() : throw new CryptographicException();
    }

    private sealed class FakeVault : ISecretVault
    {
        public Dictionary<string, byte[]> Values { get; } = new();

        public SecretProtection Protection => SecretProtection.LinuxSecretService;

        public void Write(string account, byte[] value) => Values[account] = value.ToArray();

        public byte[]? Read(string account) => Values.TryGetValue(account, out var v) ? v.ToArray() : null;

        public void Delete(string account) => Values.Remove(account);
    }

    [Fact]
    public void Mit_Verschluesselung_steht_der_Wert_nie_im_Klartext_in_der_Datei()
    {
        var store = new ProtectedSecretStore(FilePath, new FakeProtector(), null);

        store.Set("beispielmodul", "password", "Geheim-ÄÖÜ-123");

        var text = File.ReadAllText(FilePath);
        Assert.DoesNotContain("Geheim", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes("Geheim-ÄÖÜ-123")), text, StringComparison.Ordinal);
        Assert.Equal("Geheim-ÄÖÜ-123", Read(new ProtectedSecretStore(FilePath, new FakeProtector(), null), "BeispielModul", "PASSWORD"));
        Assert.True(store.Contains("beispielmodul", "password"));
        Assert.Null(store.Warning);
    }

    [Fact]
    public void Setzen_ersetzt_Loeschen_entfernt_und_Liste_zeigt_nur_Namen()
    {
        var store = new ProtectedSecretStore(FilePath, new FakeProtector(), null);
        int changes = 0;
        store.Changed += () => changes++;

        store.Set("database", "erp", "eins");
        store.Set("database", "erp", "zwei");
        store.Set("modul", "key", "x");
        Assert.Equal("zwei", Read(store, "database", "erp"));
        Assert.Equal([new SecretEntry("database", "erp"), new SecretEntry("modul", "key")], store.Entries);

        store.Remove("database", "erp");
        store.Remove("database", "erp"); // zweites Mal: nichts zu tun
        Assert.False(store.Contains("database", "erp"));
        Assert.Null(store.Get("database", "erp"));
        Assert.Equal(4, changes);
    }

    [Fact]
    public void Nicht_entschluesselbarer_Wert_gilt_als_nicht_gesetzt()
    {
        new ProtectedSecretStore(FilePath, new FakeProtector(), null).Set("m", "k", "wert");
        // anderes Konto bzw. andere Schlüssel: Entschlüsseln scheitert
        var other = new ProtectedSecretStore(FilePath, new OtherProtector(), null);

        Assert.Null(other.Get("m", "k"));
        Assert.True(other.Contains("m", "k"));
    }

    private sealed class OtherProtector : ISecretProtector
    {
        public SecretProtection Protection => SecretProtection.WindowsDpapi;
        public byte[] Protect(byte[] plain) => plain;
        public byte[] Unprotect(byte[] protectedData) => throw new CryptographicException();
    }

    [Fact]
    public void Mit_Schluesselbund_kennt_die_Datei_nur_die_Namen()
    {
        var vault = new FakeVault();
        var store = new ProtectedSecretStore(FilePath, null, vault);

        store.Set("database", "erp", "pa55");

        Assert.DoesNotContain("pa55", File.ReadAllText(FilePath), StringComparison.Ordinal);
        Assert.DoesNotContain("Value", File.ReadAllText(FilePath), StringComparison.Ordinal);
        Assert.True(vault.Values.ContainsKey("database/erp"));
        Assert.Equal("pa55", Read(store, "database", "erp"));
        store.Remove("database", "erp");
        Assert.Empty(vault.Values);
        Assert.Equal(SecretProtection.LinuxSecretService, store.Protection);
    }

    [Fact]
    public void Ohne_Schluesselbund_Datei_nur_fuer_den_Benutzer_mit_Warnung()
    {
        var store = new ProtectedSecretStore(FilePath, null, null);

        store.Set("m", "k", "offen");

        Assert.Equal(SecretProtection.FileOnly, store.Protection);
        Assert.NotNull(store.Warning);
        Assert.Equal("offen", Read(store, "m", "k"));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(FilePath));
    }

    [Fact]
    public void Nur_im_Speicher_schreibt_nichts_auf_die_Platte()
    {
        var store = new ProtectedSecretStore(FilePath, null, null, memoryOnly: true);

        store.Set("m", "k", "x");

        Assert.False(File.Exists(FilePath));
        Assert.Equal("x", Read(store, "m", "k"));
        Assert.Equal([new SecretEntry("m", "k")], store.Entries);
        Assert.NotNull(store.Warning);
    }

    [Theory]
    [InlineData("")]
    [InlineData("mit leerzeichen")]
    [InlineData("../pfad")]
    [InlineData("-anfang")]
    public void Ungueltige_Namen_werden_abgelehnt(string name)
    {
        var store = new ProtectedSecretStore(FilePath, new FakeProtector(), null);

        Assert.ThrowsAny<ArgumentException>(() => store.Set(name.Length == 0 ? "" : name, "k", "x"));
        Assert.False(ProtectedSecretStore.IsValidName(name));
    }

    [Fact]
    public void Wert_erscheint_nie_im_Text_des_Wertes()
    {
        var store = new ProtectedSecretStore(FilePath, new FakeProtector(), null);
        store.Set("m", "k", "streng");

        using var value = store.Get("m", "k")!;

        Assert.Equal("***", value.ToString());
    }

    [WindowsFact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void DPAPI_verschluesselt_fuer_den_Benutzer_und_entschluesselt_wieder()
    {
        var protector = new DpapiProtector();
        var plain = Encoding.UTF8.GetBytes("Plakette-Geheimnis");

        var encrypted = protector.Protect(plain);

        Assert.NotEqual(plain, encrypted);
        Assert.Equal(plain, protector.Unprotect(encrypted));
        Assert.Throws<CryptographicException>(() => protector.Unprotect([1, 2, 3]));
        var store = SecretStores.Create(allowUnprotected: true, FilePath);
        Assert.Equal(SecretProtection.WindowsDpapi, store.Protection);
        store.Set("m", "k", "über DPAPI");
        Assert.Equal("über DPAPI", Read(store, "m", "k"));
    }

    [Fact]
    public void Schluesselbund_von_macOS_bekommt_den_Wert_nur_ueber_stdin()
    {
        var calls = new List<(string File, IReadOnlyList<string> Args, string? Input)>();
        ToolResult Runner(string file, IReadOnlyList<string> args, byte[]? input)
        {
            calls.Add((file, args, input is null ? null : Encoding.ASCII.GetString(input)));
            if (args.Count > 0 && args[0] == "find-generic-password") return new ToolResult(0, "c2VjcmV0\n", "");
            return new ToolResult(0, "", "");
        }
        var vault = new KeychainVault(Runner);

        vault.Write("m/k", "c2VjcmV0"u8.ToArray());
        var read = vault.Read("m/k");

        Assert.Equal(["-i"], calls[0].Args);
        Assert.Contains("-X " + Convert.ToHexString("c2VjcmV0"u8.ToArray()), calls[0].Input, StringComparison.Ordinal);
        Assert.All(calls, c => Assert.DoesNotContain(c.Args, a => a.Contains("c2VjcmV0", StringComparison.Ordinal)));
        Assert.Equal("c2VjcmV0", Encoding.ASCII.GetString(read!));
    }

    [Fact]
    public void Secret_Service_unter_Linux_ueber_secret_tool_mit_stdin()
    {
        var calls = new List<(IReadOnlyList<string> Args, byte[]? Input)>();
        ToolResult Runner(string file, IReadOnlyList<string> args, byte[]? input)
        {
            calls.Add((args, input));
            return args[0] switch
            {
                "lookup" when args[^1] == "plakette/probe" => new ToolResult(1, "", ""),
                "lookup" when args[^1] == "fehlt/x" => new ToolResult(1, "", ""),
                "lookup" => new ToolResult(0, "d2VydA==", ""),
                _ => new ToolResult(0, "", ""),
            };
        }

        Assert.True(SecretToolVault.IsAvailable("secret-tool", Runner));
        Assert.False(SecretToolVault.IsAvailable("secret-tool", (_, _, _) => new ToolResult(1, "", "Cannot autolaunch D-Bus")));
        var vault = new SecretToolVault("secret-tool", Runner);
        vault.Write("m/k", "d2VydA=="u8.ToArray());

        Assert.Equal("store", calls[^1].Args[0]);
        Assert.Equal("d2VydA=="u8.ToArray(), calls[^1].Input);
        Assert.DoesNotContain(calls[^1].Args, a => a.Contains("d2VydA", StringComparison.Ordinal));
        Assert.Equal("d2VydA==", Encoding.ASCII.GetString(vault.Read("m/k")!));
        Assert.Null(vault.Read("fehlt/x"));
        Assert.Throws<SecretStoreException>(() => new SecretToolVault("secret-tool", (_, _, _) => new ToolResult(2, "", "x")).Write("m/k", [1]));
    }

    [Fact]
    public void Ablage_wird_erst_beim_ersten_Zugriff_erzeugt()
    {
        int created = 0;
        var lazy = new LazySecretStore(() => { created++; return new ProtectedSecretStore(FilePath, null, null, memoryOnly: true); });

        Assert.Equal(0, created);
        lazy.Set("m", "k", "v");
        Assert.True(lazy.Contains("m", "k"));
        Assert.Equal(1, created);
    }
}
