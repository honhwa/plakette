// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Data.Databases;

/// <summary>
/// Verbindungen ohne Server: Verbindungszeichenfolgen je Art, Zeitlimits, Zugangsdaten nie im Klartext in der Datei,
/// Passwörter an das Ziel gebunden, Ziele auf anderen Rechnern nur nach Bestätigung, relative Pfade, ODBC-Kataloge.
/// </summary>
public sealed class DatabaseConnectionTests
{
    private static DatabaseSource Server(DatabaseKind kind, DatabaseAuthentication auth = DatabaseAuthentication.None) => new()
    {
        Name = "Erp",
        Kind = kind,
        Connection = new DatabaseConnection { Server = "sql01", Port = 1433, Database = "erp", UserName = "label", Authentication = auth, CredentialKey = auth == DatabaseAuthentication.CredentialStore ? "erp" : null },
    };

    [Theory]
    [InlineData(DatabaseKind.SqlServer, "Data Source=sql01,1433", "Initial Catalog=erp", "Connect Timeout=15")]
    [InlineData(DatabaseKind.PostgreSql, "Host=sql01", "Port=1433", "Timeout=15")]
    [InlineData(DatabaseKind.MySql, "Server=sql01", "Port=1433", "Connection Timeout=15")]
    public void Verbindungszeichenfolge_je_Art_mit_Zeitlimit(DatabaseKind kind, string a, string b, string c)
    {
        var text = DatabaseConnector.DescribeWithoutSecrets(Server(kind), new DatabaseContext());
        Assert.Contains(a, text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(b, text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(c, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Zeitlimit_der_Verbindung_geht_dem_Standard_vor_und_Parameter_werden_uebernommen()
    {
        var source = Server(DatabaseKind.SqlServer);
        source.Connection.TimeoutSeconds = 3;
        source.Connection.Parameters["Command Timeout"] = "45";
        var text = DatabaseConnector.DescribeWithoutSecrets(source, new DatabaseContext());
        Assert.Contains("Connect Timeout=3", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Command Timeout=45", text, StringComparison.OrdinalIgnoreCase);

        // SEC-003: Sicherheit (TLS), Ziel und Anmeldung nie aus der Datei
        source.Connection.Parameters["TrustServerCertificate"] = "True";
        Assert.Equal(DatabaseErrorKind.Invalid, Assert.Throws<DatabaseException>(() => DatabaseConnector.DescribeWithoutSecrets(source, new DatabaseContext())).Kind);
        source.Connection.Parameters.Remove("TrustServerCertificate");

        source.Connection.Parameters["Gibtsnicht"] = "1";
        Assert.Equal(DatabaseErrorKind.Invalid, Assert.Throws<DatabaseException>(() => DatabaseConnector.DescribeWithoutSecrets(source, new DatabaseContext())).Kind);
    }

    [Fact]
    public void Geheime_Parameter_werden_nie_verwendet_und_die_Pruefung_meldet_sie()
    {
        var source = Server(DatabaseKind.SqlServer);
        source.Connection.Parameters["Password"] = "geheim123";
        var ex = Assert.Throws<DatabaseException>(() => DatabaseConnector.DescribeWithoutSecrets(source, new DatabaseContext()));
        Assert.DoesNotContain("geheim123", ex.Message);

        var document = new LabelDocument();
        document.PrimaryLabel.Databases = [source];
        var issues = LabelValidator.Validate(document);
        var secret = Assert.Single(issues, i => i.Code == "database.secret");
        Assert.DoesNotContain("geheim123", secret.Message);
    }

    [Fact]
    public void Passwort_aus_dem_Anmeldespeicher_gebunden_an_das_Ziel_nie_in_der_Datei()
    {
        var store = new MemorySecretStore();
        var logins = new DatabaseLogins(store);
        var source = Server(DatabaseKind.SqlServer, DatabaseAuthentication.CredentialStore);
        var context = new DatabaseContext { Logins = logins };

        var missing = Assert.Throws<DatabaseException>(() => DatabaseConnector.DescribeWithoutSecrets(source, context));
        Assert.Equal(DatabaseErrorKind.LoginFailed, missing.Kind);
        Assert.Equal("Datenbank „Erp“: Unter dem Schlüssel „erp“ ist kein Passwort gespeichert. Geben Sie es in der Verbindung der Datenbank ein.", missing.Message);

        logins.Save(source, "Sehr-Geheim!");
        Assert.True(logins.IsSaved(source));
        Assert.Contains("User ID=label", DatabaseConnector.DescribeWithoutSecrets(source, context), StringComparison.OrdinalIgnoreCase);

        // Ein fremdes Etikett mit demselben Schlüssel, aber anderem Server bekommt das Passwort nicht
        var foreign = Server(DatabaseKind.SqlServer, DatabaseAuthentication.CredentialStore);
        foreign.Connection.Server = "boese.example";
        Assert.Null(logins.Get(foreign));

        var document = new LabelDocument();
        document.PrimaryLabel.Databases = [source];
        var json = LabelFile.Serialize(document);
        Assert.DoesNotContain("Sehr-Geheim", json);
        Assert.Contains("\"credentialKey\": \"erp\"", json);
    }

    [Fact]
    public void Abgefragte_Anmeldung_gilt_nur_im_Speicher_dieses_Laufs()
    {
        var logins = new DatabaseLogins(new MemorySecretStore());
        var source = Server(DatabaseKind.PostgreSql, DatabaseAuthentication.Prompt);
        var context = new DatabaseContext { Logins = logins };
        Assert.Equal("Datenbank „Erp“: Benutzername und Passwort sind nötig.", Assert.Throws<DatabaseException>(() => DatabaseConnector.DescribeWithoutSecrets(source, context)).Message);
        logins.Remember(source, "anna", "pw");
        Assert.True(logins.HasSession(source));
        Assert.Contains("Username=anna", DatabaseConnector.DescribeWithoutSecrets(source, context), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("***", logins.Get(source)!.Password!.ToString());
        logins.Forget(source);
        Assert.False(logins.HasSession(source));
    }

    [Fact]
    public void Ziele_auf_anderen_Rechnern_nur_nach_Bestaetigung()
    {
        var unc = new DatabaseSource { Name = "Csv", Connection = new DatabaseConnection { FilePath = @"\\server\freigabe\daten.csv" } };
        Assert.Equal(@"\\server\freigabe\daten.csv", DatabaseConnector.RemoteTarget(unc));
        var blocked = Assert.Throws<DatabaseException>(() => DatabaseReader.Read(unc, new DatabaseContext(), new Dictionary<string, string>(), null, default));
        Assert.Equal(DatabaseErrorKind.RemoteBlocked, blocked.Kind);
        Assert.Contains("anderen Rechner", blocked.Message);
        DatabaseConnector.CheckRemote(unc, new DatabaseContext { ConfirmedTargets = new HashSet<string> { @"\\server\freigabe\daten.csv" } });
        DatabaseConnector.CheckRemote(unc, new DatabaseContext { AllowRemote = true });

        Assert.Equal("sqlserver://sql01:1433", DatabaseConnector.RemoteTarget(Server(DatabaseKind.SqlServer, DatabaseAuthentication.Integrated)));
        // SEC-018: auch mit gespeichertem bzw. eingegebenem Passwort – es ginge sonst an einen fremden Server
        Assert.Equal("sqlserver://sql01:1433", DatabaseConnector.RemoteTarget(Server(DatabaseKind.SqlServer, DatabaseAuthentication.CredentialStore)));
        var local = Server(DatabaseKind.SqlServer, DatabaseAuthentication.Integrated);
        local.Connection.Server = @"localhost\SQLEXPRESS";
        Assert.Null(DatabaseConnector.RemoteTarget(local));
        Assert.Null(DatabaseConnector.RemoteTarget(new DatabaseSource { Connection = new DatabaseConnection { FilePath = @"C:\daten\a.csv" } }));
    }

    [Theory]
    [InlineData(@"\\server\share\a.csv", true)]
    [InlineData("//server/share/a.csv", true)]
    [InlineData(@"\\?\UNC\server\share\a.csv", true)]
    [InlineData(@"\\?\C:\a.csv", false)]
    [InlineData(@"\\.\pipe\x", false)]
    [InlineData("file://server/share/a.csv", true)]
    [InlineData("daten/a.csv", false)]
    [InlineData(null, false)]
    public void Pfade_auf_anderen_Rechnern_erkennen(string? path, bool remote) => Assert.Equal(remote, DatabasePaths.IsRemote(path));

    [Fact]
    public void Relative_Pfade_ab_Etikettordner_und_Speichern_unter_rechnet_um()
    {
        using var folder = new TempFolder();
        var labels = Directory.CreateDirectory(folder.File("etiketten")).FullName;
        var data = Directory.CreateDirectory(folder.File("etiketten", "daten")).FullName;
        var other = Directory.CreateDirectory(folder.File("andere")).FullName;
        var csv = Path.Combine(data, "a.csv");

        Assert.Equal("daten/a.csv", DatabasePaths.ForSaving(csv, labels));
        Assert.Equal(csv, DatabasePaths.ForSaving(csv, other));
        Assert.Equal(Path.GetFullPath(csv), DatabasePaths.Resolve("daten/a.csv", labels));
        Assert.Equal(new DatabaseContext { LabelFolder = labels }.ResolvePath("daten/a.csv"), Path.GetFullPath(csv));

        var document = new LabelDocument();
        document.PrimaryLabel.Databases = [new DatabaseSource { Name = "A", Connection = new DatabaseConnection { FilePath = "daten/a.csv" } }, new DatabaseSource { Name = "B", Connection = new DatabaseConnection { FilePath = csv } }];
        Assert.Equal(1, DatabasePaths.PrepareSave(document, labels, other));
        Assert.Equal("../etiketten/daten/a.csv", document.PrimaryLabel.Databases[0].Connection.FilePath);
        Assert.Equal(csv, document.PrimaryLabel.Databases[1].Connection.FilePath);
        Assert.Equal(2, DatabasePaths.PrepareSave(document, other, labels));
        Assert.Equal("daten/a.csv", document.PrimaryLabel.Databases[0].Connection.FilePath);
        Assert.Equal("daten/a.csv", document.PrimaryLabel.Databases[1].Connection.FilePath);
    }

    [Fact]
    public void Access_nur_unter_Windows_Oracle_ueber_ODBC()
    {
        var access = new DatabaseSource { Name = "A", Kind = DatabaseKind.Access, Connection = new DatabaseConnection { FilePath = "a.accdb" } };
        if (OperatingSystem.IsWindows()) Assert.Null(DatabaseConnector.Unavailable(access));
        else Assert.Contains("nur unter Windows", DatabaseConnector.Unavailable(access));
        var oracle = new DatabaseSource { Name = "O", Kind = DatabaseKind.Oracle, Connection = new DatabaseConnection { Server = "ora" } };
        Assert.Contains("ODBC", DatabaseConnector.Unavailable(oracle));
        oracle.Connection.Dsn = "ORA";
        Assert.Null(DatabaseConnector.Unavailable(oracle));
        Assert.Contains("DSN=ORA", DatabaseConnector.DescribeWithoutSecrets(oracle, new DatabaseContext()), StringComparison.OrdinalIgnoreCase);
    }

    [WindowsFact]
    public void Odbc_ohne_Datenquelle_meldet_fehlenden_Treiber_uebersetzt()
    {
        var source = new DatabaseSource { Name = "O", Kind = DatabaseKind.Odbc, Connection = new DatabaseConnection { Dsn = "Plakette-Test-gibt-es-nicht" } };
        var ex = Assert.Throws<DatabaseException>(() => DatabaseReader.Test(source, new DatabaseContext(), default));
        Assert.Equal(DatabaseErrorKind.ProviderNotFound, ex.Kind);
        Assert.StartsWith("Der Datenbanktreiber wurde nicht gefunden:", ex.Message);
    }

    [Fact]
    public void Neu_verbinden_wird_nicht_geoeffnet()
    {
        var source = new DatabaseSource { Name = "Alt", NeedsReconnect = true, ReconnectHint = "Zugang neu eingeben", Connection = new DatabaseConnection { FilePath = "a.csv" } };
        var ex = Assert.Throws<DatabaseException>(() => DatabaseReader.Read(source, new DatabaseContext(), new Dictionary<string, string>(), null, default));
        Assert.Equal(DatabaseErrorKind.ReconnectNeeded, ex.Kind);
        Assert.Equal("Die Verbindung der Datenbank „Alt“ muss neu gewählt werden. Zugang neu eingeben", ex.Message);
    }

    [Fact]
    public void Odbc_ini_wird_gelesen()
    {
        var ini = OdbcCatalogTestsSample;
        var sections = OdbcCatalog.ParseIni(ini);
        Assert.Equal("PostgreSQL Unicode", sections["Lager"]["Driver"]);
        Assert.True(sections.ContainsKey("ODBC Data Sources"));
        Assert.NotNull(OdbcCatalog.Sources());
        Assert.NotNull(OdbcCatalog.Drivers());
        Assert.NotEmpty(OdbcCatalog.IniFiles("odbc.ini"));
    }

    private const string OdbcCatalogTestsSample = """
        ; Kommentar
        [ODBC Data Sources]
        Lager = PostgreSQL Unicode

        [Lager]
        Driver = PostgreSQL Unicode
        Servername = db
        """;

    [Fact]
    public void Feldnamen_aus_Spalten_sind_gueltig_und_eindeutig()
    {
        var fields = DatabaseSchema.FieldsFor(["Artikel-Nr.", "Artikel Nr", "2. Preis", "", "Grüße"]);
        Assert.Equal(["Artikel_Nr", "Artikel_Nr_2", "_2_Preis", "Feld", "Grüße"], fields.Select(f => f.Name));
        Assert.Equal("Artikel-Nr.", fields[0].Column);
        Assert.Null(fields[4].Column);
        Assert.All(fields, f => Assert.True(Variable.IsValidName(f.Name)));
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Artikel" };
        Assert.Equal("artikel_2", DatabaseSchema.DatabaseNameFor("artikel.csv", taken));
        Assert.Equal("Kunden", DatabaseSchema.DatabaseNameFor("dbo.Kunden", taken));
    }

    [Fact]
    public void Anmeldespeicher_des_Programms_ist_die_geschuetzte_Ablage_der_Einstellungen()
    {
        // Zusammenführung B9/B18: DatabaseLogins.Current liest und schreibt PlaketteSecrets (Modul „database“)
        var old = Plakette.Core.Settings.Secrets.PlaketteSecrets.Current;
        var store = new MemorySecretStore();
        Plakette.Core.Settings.Secrets.PlaketteSecrets.Use(store);
        try
        {
            var source = Server(DatabaseKind.SqlServer, DatabaseAuthentication.CredentialStore);
            DatabaseLogins.Current.Save(source, "Sehr-Geheim!");
            string key = DatabaseLogins.StoreKey(source);
            Assert.True(Plakette.Core.Settings.Secrets.ProtectedSecretStore.IsValidName(key));
            Assert.True(store.Contains(Plakette.Core.Settings.Secrets.PlaketteSecrets.DatabaseModule, key));
            Assert.True(DatabaseLogins.Current.IsSaved(source));
            // Ein anderes Ziel mit demselben Schlüssel bekommt das Passwort nicht
            source.Connection!.Server = "anderer-server";
            Assert.False(DatabaseLogins.Current.IsSaved(source));
        }
        finally
        {
            Plakette.Core.Settings.Secrets.PlaketteSecrets.Use(old);
        }
    }
}
