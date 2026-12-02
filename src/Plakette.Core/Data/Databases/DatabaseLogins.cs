// SPDX-License-Identifier: MIT
using System.Security.Cryptography;
using System.Text;
using Plakette.Core.Extensibility;
using Plakette.Core.Settings.Secrets;

namespace Plakette.Core.Data.Databases;

/// <summary>Benutzer und Passwort für eine Verbindung. Das Passwort ist ein <see cref="SecretValue"/> und erscheint nie in Texten.</summary>
/// <param name="UserName">Benutzername; null = der aus der Verbindung.</param>
/// <param name="Password">Passwort; null = keines.</param>
public sealed record DatabaseLogin(string? UserName, SecretValue? Password);

/// <summary>Liefert Anmeldungen für Datenbanken (nie aus der Etikettdatei).</summary>
public interface IDatabaseLogins
{
    /// <summary>Die Anmeldung für <paramref name="database"/>; null = keine bekannt (bei „beim Öffnen abfragen“ fragt die Oberfläche).</summary>
    DatabaseLogin? Get(DatabaseSource database);
}

/// <summary>
/// Anmeldungen ohne Klartext in der Datei: <see cref="DatabaseAuthentication.Prompt"/> hält die eingegebenen Werte nur im
/// Speicher dieses Laufs, <see cref="DatabaseAuthentication.CredentialStore"/> liest das Passwort aus dem Anmeldespeicher
/// (<see cref="Store"/>, Modulkennung <see cref="ModuleId"/>). Der Schlüssel im Speicher bindet das Passwort an Art,
/// Server, Port, Datenbank, DSN und Benutzer: Ein fremdes Etikett, das denselben <c>credentialKey</c> mit einem anderen
/// Server nennt, bekommt das Passwort nicht.
/// </summary>
/// <remarks>
/// Die Anmeldungen des Programms (<see cref="Current"/>) lesen und schreiben die geheimen Werte des Programms
/// (<see cref="PlaketteSecrets.Current"/>, B18: vom System geschützte Ablage, Modul <see cref="PlaketteSecrets.DatabaseModule"/>);
/// die App setzt die Ablage beim Start, ohne sie gilt der Speicher dieses Laufs. Tests setzen eigene Anmeldungen mit
/// <see cref="Use"/>.
/// </remarks>
public sealed class DatabaseLogins : IDatabaseLogins
{
    /// <summary>Modulkennung im Anmeldespeicher (wie die Seite Einstellungen, B18).</summary>
    public const string ModuleId = PlaketteSecrets.DatabaseModule;

    private readonly Dictionary<string, (string? User, SecretValue Password)> _session = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    /// <summary>Mit einem Anmeldespeicher.</summary>
    public DatabaseLogins(IModuleSecretStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        Store = store;
    }

    /// <summary>Die Anmeldungen des Programms.</summary>
    public static DatabaseLogins Current { get; private set; } = new(new ProgramSecrets());

    /// <summary>Setzt den Anmeldespeicher des Programms (B18: dauerhafte Ablage). Gibt den vorigen zurück (Tests stellen ihn wieder her).</summary>
    public static DatabaseLogins Use(DatabaseLogins logins)
    {
        ArgumentNullException.ThrowIfNull(logins);
        var old = Current;
        Current = logins;
        return old;
    }

    /// <summary>Der Anmeldespeicher.</summary>
    public IModuleSecretStore Store { get; }

    /// <inheritdoc/>
    public DatabaseLogin? Get(DatabaseSource database)
    {
        ArgumentNullException.ThrowIfNull(database);
        var connection = database.Connection ?? new DatabaseConnection();
        switch (connection.Authentication)
        {
            case DatabaseAuthentication.Prompt:
                lock (_lock)
                {
                    return _session.TryGetValue(TargetKey(database), out var entry)
                        ? new DatabaseLogin(entry.User, entry.Password.Use(p => new SecretValue(p)))
                        : null;
                }
            case DatabaseAuthentication.CredentialStore when !string.IsNullOrWhiteSpace(connection.CredentialKey):
                var secret = Store.Get(ModuleId, StoreKey(database));
                return secret is null ? null : new DatabaseLogin(connection.UserName, secret);
            default:
                return null;
        }
    }

    /// <summary>Merkt die beim Öffnen eingegebene Anmeldung für diesen Lauf (nur im Speicher).</summary>
    public void Remember(DatabaseSource database, string? userName, ReadOnlySpan<char> password)
    {
        ArgumentNullException.ThrowIfNull(database);
        lock (_lock)
        {
            var key = TargetKey(database);
            if (_session.Remove(key, out var old)) old.Password.Dispose();
            _session[key] = (userName, new SecretValue(password));
        }
    }

    /// <summary>Vergisst die eingegebene Anmeldung (z. B. nach „Anmeldung fehlgeschlagen“).</summary>
    public void Forget(DatabaseSource database)
    {
        ArgumentNullException.ThrowIfNull(database);
        lock (_lock)
        {
            if (_session.Remove(TargetKey(database), out var old)) old.Password.Dispose();
        }
    }

    /// <summary>Gibt es eine eingegebene Anmeldung für diesen Lauf?</summary>
    public bool HasSession(DatabaseSource database)
    {
        lock (_lock) return _session.ContainsKey(TargetKey(database));
    }

    /// <summary>Legt das Passwort im Anmeldespeicher ab (gebunden an das Ziel der Verbindung).</summary>
    public void Save(DatabaseSource database, ReadOnlySpan<char> password)
    {
        ArgumentNullException.ThrowIfNull(database);
        Store.Set(ModuleId, StoreKey(database), password);
    }

    /// <summary>Steht ein Passwort im Anmeldespeicher?</summary>
    public bool IsSaved(DatabaseSource database) =>
        !string.IsNullOrWhiteSpace(database?.Connection?.CredentialKey) && Store.Contains(ModuleId, StoreKey(database));

    /// <summary>
    /// Schlüssel im Anmeldespeicher: <c>credentialKey</c> (nur die erlaubten Zeichen, höchstens 60) und ein Prüfwert des
    /// Ziels (Art, Server, Port, Datenbank, DSN, Datei, Benutzer; SHA-256, 16 Hex-Zeichen) – so gilt die Bindung an das
    /// Ziel auch in der geschützten Ablage, deren Namen nur Buchstaben, Ziffern und <c>. _ : -</c> erlauben.
    /// </summary>
    public static string StoreKey(DatabaseSource database)
    {
        ArgumentNullException.ThrowIfNull(database);
        string key = (database.Connection?.CredentialKey ?? "").Trim();
        var name = new StringBuilder();
        foreach (char c in key)
        {
            if (name.Length >= 60) break;
            if (char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-') name.Append(c);
        }
        if (name.Length == 0 || !char.IsAsciiLetterOrDigit(name[0])) name.Insert(0, 'k');
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key.ToLowerInvariant() + "\u001F" + TargetKey(database)));
        return name + ":" + Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }

    /// <summary>Das Ziel der Verbindung als Schlüssel (ohne Geheimnisse).</summary>
    public static string TargetKey(DatabaseSource database)
    {
        ArgumentNullException.ThrowIfNull(database);
        var c = database.Connection ?? new DatabaseConnection();
        return string.Join("\u001F", database.Kind.ToString(), c.Server?.Trim() ?? "", c.Port?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "",
            c.Database?.Trim() ?? "", c.Dsn?.Trim() ?? "", c.FilePath?.Trim() ?? "", c.UserName?.Trim() ?? "").ToLowerInvariant();
    }

    /// <summary>Die geheimen Werte des Programms, wie sie gerade gelten (<see cref="PlaketteSecrets.Current"/>).</summary>
    private sealed class ProgramSecrets : IModuleSecretStore
    {
        public SecretValue? Get(string moduleId, string key) => PlaketteSecrets.Current.Get(moduleId, key);

        public void Set(string moduleId, string key, ReadOnlySpan<char> value) => PlaketteSecrets.Current.Set(moduleId, key, value);

        public void Remove(string moduleId, string key) => PlaketteSecrets.Current.Remove(moduleId, key);

        public bool Contains(string moduleId, string key) => PlaketteSecrets.Current.Contains(moduleId, key);
    }
}
