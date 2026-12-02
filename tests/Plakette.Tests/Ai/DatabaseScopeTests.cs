// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Model;
using Plakette.Core.Security;
using Plakette.Tests.Security;

namespace Plakette.Tests.Ai;

/// <summary>
/// Zentrale Korrektur aus C9 (Entscheidung des Koordinators vom 01.12.2026, Spezifikation 0.3 §6.8): Im Bereich
/// <see cref="PathGuard.TrustedHostsOnly"/> gelten weder <see cref="DatabaseContext.AllowRemote"/> noch
/// <see cref="DatabaseContext.ConfirmedTargets"/> – Datenbankdateien auf Rechnern außerhalb von <c>files.trustedHosts</c> und
/// Server auf anderen Rechnern werden ohne Zugriff abgelehnt. Außerhalb des Bereichs bleibt alles wie vorher. Ohne
/// Netzwerk: nur Pfade, die nie geöffnet werden (CheckFile/CheckRemote greifen nicht zu), Nachweis über PathGuard.Decided.
/// </summary>
[Collection(PathGuardCollection.Name)]
public sealed class DatabaseScopeTests
{
    private const string Untrusted = @"\\c9-fremd\freigabe\kunden.csv";
    private const string Trusted = @"\\localhost\c9-gibt-es-nicht\kunden.csv";

    private static DatabaseContext[] Contexts(string path) =>
    [
        new DatabaseContext { AllowRemote = true, AllowCustomQueries = true },
        new DatabaseContext { ConfirmedTargets = new HashSet<string>([path, @"\\c9-fremd", "c9-fremd", "sqlserver://c9-datenbank.example"], StringComparer.OrdinalIgnoreCase) },
        new DatabaseContext(),
    ];

    private static void Guarded(Action test)
    {
        try
        {
            test();
        }
        finally
        {
            PathGuard.ResetForTests();
        }
    }

    [Fact]
    public void Im_Bereich_der_KI_gelten_AllowRemote_und_Bestaetigungen_fuer_Dateien_nicht() => Guarded(() =>
    {
        var decided = new List<(string Path, string? Denial)>();
        void Handler(string path, string? denial) => decided.Add((path, denial));
        PathGuard.Decided += Handler;
        try
        {
            foreach (var mode in new[] { RemoteFileAccess.Allow, RemoteFileAccess.Ask, RemoteFileAccess.Deny })
            {
                PathGuard.Configure(mode, ["localhost"]);
                foreach (var context in Contexts(Untrusted))
                {
                    decided.Clear();
                    using (PathGuard.TrustedHostsOnly())
                    {
                        var ex = Assert.Throws<DatabaseException>(() => DatabaseConnector.CheckFile(Untrusted, context));
                        Assert.Equal(DatabaseErrorKind.RemoteBlocked, ex.Kind);
                        Assert.Contains("files.trustedHosts", ex.Message, StringComparison.Ordinal);
                        // Auch über die Quelle (CheckRemote prüft die Datei zuerst)
                        Assert.Throws<DatabaseException>(() => DatabaseConnector.CheckRemote(Csv(Untrusted), context));
                        // Ein Rechner aus files.trustedHosts ist erlaubt – ohne die Datei zu öffnen
                        DatabaseConnector.CheckFile(Trusted, context);
                    }
                    Assert.Contains(decided, d => d.Path == Untrusted && d.Denial is not null);
                    Assert.DoesNotContain(decided, d => d.Path.Contains("c9-fremd", StringComparison.Ordinal) && d.Denial is null);
                    Assert.Contains(decided, d => d.Path == Trusted && d.Denial is null);
                }
            }
        }
        finally
        {
            PathGuard.Decided -= Handler;
        }
    });

    [Fact]
    public void Im_Bereich_der_KI_wird_ein_Server_auf_einem_anderen_Rechner_nie_erreicht() => Guarded(() =>
    {
        PathGuard.Configure(RemoteFileAccess.Allow, ["c9-datenbank.example"]);
        var server = new DatabaseSource
        {
            Name = "Kunden", Kind = DatabaseKind.SqlServer, Connection = new DatabaseConnection { Server = "c9-datenbank.example", Database = "erp" },
        };
        foreach (var context in Contexts(Untrusted))
        {
            using (PathGuard.TrustedHostsOnly())
            {
                var ex = Assert.Throws<DatabaseException>(() => DatabaseConnector.CheckRemote(server, context));
                Assert.Equal(DatabaseErrorKind.RemoteBlocked, ex.Kind);
            }
        }
        // Ein Server auf diesem Rechner bleibt erlaubt
        var local = new DatabaseSource { Name = "Lokal", Kind = DatabaseKind.SqlServer, Connection = new DatabaseConnection { Server = "localhost", Database = "erp" } };
        using (PathGuard.TrustedHostsOnly()) DatabaseConnector.CheckRemote(local, new DatabaseContext());
    });

    [Fact]
    public void Ausserhalb_des_Bereichs_bleibt_alles_wie_vorher() => Guarded(() =>
    {
        PathGuard.Configure(RemoteFileAccess.Ask, null);
        // Vertrauenswürdiger Rahmen bzw. Bestätigung lassen Dateien und Server zu
        DatabaseConnector.CheckFile(Untrusted, new DatabaseContext { AllowRemote = true });
        DatabaseConnector.CheckFile(Untrusted, new DatabaseContext { ConfirmedTargets = new HashSet<string>([Untrusted]) });
        Assert.Equal(DatabaseErrorKind.RemoteBlocked, Assert.Throws<DatabaseException>(() => DatabaseConnector.CheckFile(Untrusted, new DatabaseContext())).Kind);
        var server = new DatabaseSource { Name = "Kunden", Kind = DatabaseKind.SqlServer, Connection = new DatabaseConnection { Server = "c9-datenbank.example" } };
        DatabaseConnector.CheckRemote(server, new DatabaseContext { AllowRemote = true });
        DatabaseConnector.CheckRemote(server, new DatabaseContext { ConfirmedTargets = new HashSet<string>(["sqlserver://c9-datenbank.example"]) });
        Assert.Throws<DatabaseException>(() => DatabaseConnector.CheckRemote(server, new DatabaseContext()));
        // files.remote = Deny gilt auch nach einer Bestätigung, AllowRemote geht weiter vor (wie bisher)
        PathGuard.Configure(RemoteFileAccess.Deny, null);
        Assert.Equal(DatabaseErrorKind.Invalid, Assert.Throws<DatabaseException>(() =>
            DatabaseConnector.CheckFile(Untrusted, new DatabaseContext { ConfirmedTargets = new HashSet<string>([Untrusted]) })).Kind);
        DatabaseConnector.CheckFile(Untrusted, new DatabaseContext { AllowRemote = true });
        // LocalOnly geht im und außerhalb des Bereichs vor
        using (PathGuard.LocalOnly())
        {
            Assert.Throws<DatabaseException>(() => DatabaseConnector.CheckFile(Untrusted, new DatabaseContext { AllowRemote = true }));
            using (PathGuard.TrustedHostsOnly()) Assert.Throws<DatabaseException>(() => DatabaseConnector.CheckFile(Trusted, new DatabaseContext { AllowRemote = true }));
        }
    });

    [Fact]
    public void Lokale_Dateien_und_Geraete_unveraendert() => Guarded(() =>
    {
        var local = Path.Combine(Path.GetTempPath(), "c9-lokal.csv");
        using (PathGuard.TrustedHostsOnly())
        {
            DatabaseConnector.CheckFile(local, new DatabaseContext());
            if (OperatingSystem.IsWindows())
                Assert.Equal(DatabaseErrorKind.Invalid, Assert.Throws<DatabaseException>(() => DatabaseConnector.CheckFile(@"\\.\COM1", new DatabaseContext { AllowRemote = true })).Kind);
        }
    });

    private static DatabaseSource Csv(string path) => new()
    {
        Name = "Kunden", Kind = DatabaseKind.Csv, Connection = new DatabaseConnection { FilePath = path },
        Tables = [new DatabaseTable { Name = "kunden", Fields = [new DatabaseField { Name = "Name" }] }],
    };
}
