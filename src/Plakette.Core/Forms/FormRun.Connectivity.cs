// SPDX-License-Identifier: MIT
using System.Data.Common;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Forms;

// Konnektivität: TCP/IP, HTTP, Webdienst, seriell, SQL
internal sealed partial class FormRun
{
    /// <summary>Kennung der geheimen Werte der Formulare (Anmeldung für HTTP und Webdienste).</summary>
    internal const string SecretModule = "forms";

    /// <summary>Größte Antwort, die gelesen wird (16 MiB).</summary>
    internal const int MaxReplyBytes = 16 * 1024 * 1024;

    // ================= TCP/IP =================

    private async Task SendTcpAsync(FormAction action, CancellationToken ct)
    {
        string host = Text(action, "host").Trim();
        long port = Number(action, "port");
        if (host.Length == 0) throw new FormActionException(FormStrings.Form_Run_HostMissing);
        if (port is < 1 or > 65535) throw new FormActionException(Format(FormStrings.Form_Run_AmountRange, FormCatalog.PropertyName("port"), port, 65535));
        var encoding = EncodingOf(Raw(action, "encoding"));
        byte[] data = encoding.GetBytes(Text(action, "data"));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(Number(action, "timeoutSeconds"), 1, 600)));
        if (Flag(action, "replyToSender")) session.Log(FormTraceKind.Warning, FormStrings.Form_Run_NoSender, action.Id, 0);
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync(host, (int)port, timeout.Token).ConfigureAwait(false);
            var stream = client.GetStream();
            await stream.WriteAsync(data, timeout.Token).ConfigureAwait(false);
            await stream.FlushAsync(timeout.Token).ConfigureAwait(false);
            if (Flag(action, "waitForReply"))
            {
                client.Client.Shutdown(SocketShutdown.Send);
                var reply = await ReadAllAsync(stream, timeout.Token).ConfigureAwait(false);
                if (Raw(action, "replyVariable") is { Length: > 0 } variable) await SetAsync(variable, encoding.GetString(reply), ct).ConfigureAwait(false);
            }
            long delay = Math.Clamp(Number(action, "disconnectDelayMs"), 0, 60_000);
            if (delay > 0) await Task.Delay(TimeSpan.FromMilliseconds(delay), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new FormActionException(Format(FormStrings.Form_Run_Timeout, host + ":" + port.ToString(CultureInfo.InvariantCulture)));
        }
        catch (SocketException ex)
        {
            throw new FormActionException(Format(FormStrings.Form_Run_ConnectFailed, host + ":" + port.ToString(CultureInfo.InvariantCulture), ex.SocketErrorCode));
        }
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            int read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
            if (read == 0) break;
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxReplyBytes) throw new FormActionException(Format(FormStrings.Form_Run_ReplyTooLarge, MaxReplyBytes / (1024 * 1024)));
        }
        return buffer.ToArray();
    }

    // ================= HTTP =================

    private async Task HttpRequestAsync(FormAction action, CancellationToken ct)
    {
        var uri = HttpTarget(Text(action, "url"));
        var request = new HttpRequestMessage(new HttpMethod(Raw(action, "method")), uri);
        var encoding = EncodingOf(Raw(action, "encoding"));
        if (Raw(action, "method") is not ("GET" or "HEAD" or "DELETE") || Raw(action, "content").Length > 0)
        {
            request.Content = new StringContent(Text(action, "content"), encoding);
            if (MediaTypeHeaderValue.TryParse(Raw(action, "contentType"), out var type))
            {
                type.CharSet ??= encoding.WebName;
                request.Content.Headers.ContentType = type;
            }
        }
        foreach (var line in Lines(Text(action, "headers")))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) throw new FormActionException(Format(FormStrings.Form_Run_HeaderInvalid, line));
            string name = line[..colon].Trim(), value = line[(colon + 1)..].Trim();
            if (!request.Headers.TryAddWithoutValidation(name, value) && request.Content is not null) request.Content.Headers.TryAddWithoutValidation(name, value);
        }
        Authorize(action, request);
        var timeout = TimeSpan.FromSeconds(Math.Clamp(Number(action, "timeoutSeconds"), 1, 600));
        if (Raw(action, "executionMode") == "background")
        {
            // Nicht warten: Ergebnis und Fehler nur im Protokoll
            _ = Task.Run(async () =>
            {
                try { await SendHttpAsync(request, timeout, CancellationToken.None).ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { session.Log(FormTraceKind.Warning, Format(FormStrings.Form_Trace_Background, NameOf(action), Message(ex)), action.Id, 0); }
            }, CancellationToken.None);
            return;
        }
        var (status, body) = await SendHttpAsync(request, timeout, ct).ConfigureAwait(false);
        if (Raw(action, "statusVariable") is { Length: > 0 } statusVariable) await SetAsync(statusVariable, status.ToString(CultureInfo.InvariantCulture), ct).ConfigureAwait(false);
        if (Raw(action, "responseVariable") is { Length: > 0 } responseVariable) await SetAsync(responseVariable, body, ct).ConfigureAwait(false);
    }

    private static Uri HttpTarget(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new FormActionException(Format(FormStrings.Form_Run_UrlInvalid, url));
        if (uri.UserInfo.Length > 0) throw new FormActionException(FormStrings.Form_Run_UrlWithCredentials);
        return uri;
    }

    /// <summary>
    /// Anmeldung (Basic) mit dem geheimen Wert aus der Ablage – nie aus der Datei. SEC-014: Der Wert ist an Rechner und Port
    /// gebunden (<see cref="SecretKeyFor"/>) und geht nur über https; ein fremdes Formular mit demselben <c>credentialKey</c>
    /// und einer anderen Adresse bekommt ihn nicht.
    /// </summary>
    private void Authorize(FormAction action, HttpRequestMessage request)
    {
        string user = Text(action, "user");
        string key = Raw(action, "credentialKey").Trim();
        if (user.Length == 0 && key.Length == 0) return;
        var uri = request.RequestUri!;
        if (uri.Scheme != Uri.UriSchemeHttps) throw new FormActionException(Format(FormStrings.Form_Run_SecretNeedsHttps, uri.Host));
        string bound = key.Length == 0 ? "" : SecretKeyFor(key, uri);
        if (bound.Length == 0 || Services.Secrets?.Get(SecretModule, bound) is not { } secret)
            throw new FormActionException(Format(FormStrings.Form_Run_SecretMissing, bound.Length == 0 ? key : bound));
        using (secret)
        {
            string token = "";
            secret.Use(span => token = Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + new string(span))));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", token);
        }
    }

    /// <summary>
    /// Name des geheimen Werts eines Formulars im Bereich „forms“: <c>credentialKey:rechner:port</c> (nur erlaubte Zeichen,
    /// höchstens 100; ein langer Rechnername wird gekürzt und mit einem Prüfwert ergänzt), z. B. <c>erp:erp.firma.de:443</c>.
    /// </summary>
    internal static string SecretKeyFor(string credentialKey, Uri uri)
    {
        static string Part(string text, int max)
        {
            var b = new StringBuilder();
            foreach (char c in text.ToLowerInvariant())
            {
                if (b.Length >= max) break;
                b.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '-');
            }
            return b.ToString();
        }
        string name = Part(credentialKey.Trim(), 40);
        if (name.Length == 0 || !char.IsAsciiLetterOrDigit(name[0])) name = "k" + name;
        string host = Part(uri.IdnHost, 200);
        if (host.Length > 50)
            host = host[..33] + "-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(host)), 0, 8).ToLowerInvariant();
        return name + ":" + host + ":" + uri.Port.ToString(CultureInfo.InvariantCulture);
    }

    private async Task<(int Status, string Body)> SendHttpAsync(HttpRequestMessage request, TimeSpan timeout, CancellationToken ct)
    {
        using var client = new HttpClient(Services.HttpHandler(), disposeHandler: true) { Timeout = timeout };
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var bytes = await ReadAllAsync(stream, ct).ConfigureAwait(false);
            var charset = response.Content.Headers.ContentType?.CharSet;
            Encoding encoding;
            try { encoding = charset is { Length: > 0 } ? Encoding.GetEncoding(charset.Trim('"')) : Encoding.UTF8; }
            catch (ArgumentException) { encoding = Encoding.UTF8; }
            return ((int)response.StatusCode, encoding.GetString(bytes));
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new FormActionException(Format(FormStrings.Form_Run_Timeout, request.RequestUri?.Host ?? ""));
        }
        finally
        {
            request.Dispose();
        }
    }

    // ================= Webdienst (SOAP) =================

    private async Task WebServiceAsync(FormAction action, CancellationToken ct)
    {
        string url = Text(action, "url").Trim();
        if (url.Length == 0 && Text(action, "wsdl") is { Length: > 0 } wsdl) url = wsdl.Split('?')[0];
        var uri = HttpTarget(url);
        string method = Raw(action, "method").Trim();
        if (method.Length == 0 || !IsXmlName(method)) throw new FormActionException(Format(FormStrings.Form_Run_MethodInvalid, method));
        XNamespace ns = Raw(action, "namespace");
        XNamespace soap = "http://schemas.xmlsoap.org/soap/envelope/";
        var call = new XElement(ns + method);
        foreach (var (name, value) in Pairs(Raw(action, "parameters")))
        {
            if (!IsXmlName(name)) throw new FormActionException(Format(FormStrings.Form_Run_MethodInvalid, name));
            call.Add(new XElement(ns + name, session.Render(value, context)));
        }
        var envelope = new XDocument(new XElement(soap + "Envelope", new XAttribute(XNamespace.Xmlns + "soap", soap), new XElement(soap + "Body", call)));
        var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new StringContent(envelope.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "text/xml") };
        string soapAction = Raw(action, "soapAction") is { Length: > 0 } a ? a : ns.NamespaceName.TrimEnd('/') + "/" + method;
        request.Headers.TryAddWithoutValidation("SOAPAction", "\"" + soapAction + "\"");
        Authorize(action, request);
        var (status, body) = await SendHttpAsync(request, TimeSpan.FromSeconds(Math.Clamp(Number(action, "timeoutSeconds"), 1, 600)), ct).ConfigureAwait(false);
        string result = SoapResult(body, method);
        if (status >= 400) throw new FormActionException(Format(FormStrings.Form_Run_HttpStatus, status, result));
        if (Raw(action, "resultVariable") is { Length: > 0 } variable) await SetAsync(variable, result, ct).ConfigureAwait(false);
    }

    private static bool IsXmlName(string name)
    {
        try { XmlConvert.VerifyNCName(name); return true; }
        catch (XmlException) { return false; }
    }

    /// <summary>Das Ergebnis einer SOAP-Antwort: Text von „MethodeResult“, sonst des ersten Elements im Body, sonst ein Fehlertext.</summary>
    internal static string SoapResult(string body, string method)
    {
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using var reader = XmlReader.Create(new StringReader(body), settings);
            var document = XDocument.Load(reader);
            var bodyElement = document.Descendants().FirstOrDefault(e => e.Name.LocalName == "Body");
            if (bodyElement is null) return body;
            if (bodyElement.Descendants().FirstOrDefault(e => e.Name.LocalName == "Fault") is { } fault)
                return fault.Descendants().FirstOrDefault(e => e.Name.LocalName == "faultstring")?.Value ?? fault.Value;
            var result = bodyElement.Descendants().FirstOrDefault(e => e.Name.LocalName == method + "Result")
                ?? bodyElement.Elements().FirstOrDefault()?.Elements().FirstOrDefault() ?? bodyElement.Elements().FirstOrDefault();
            return result?.Value ?? "";
        }
        catch (XmlException)
        {
            return body;
        }
    }

    // ================= Seriell =================

    private FormSerialPort SerialSettings(FormAction action) => new()
    {
        Port = Text(action, "port").Trim(),
        BaudRate = (int)Math.Clamp(Number(action, "baudRate"), 50, 4_000_000),
        DataBits = (int)Math.Clamp(Number(action, "dataBits"), 5, 8),
        Parity = Raw(action, "parity"),
        StopBits = Raw(action, "stopBits"),
        Handshake = Raw(action, "handshake"),
    };

    private ISerialConnection OpenSerial(FormSerialPort settings)
    {
        if (settings.Port.Length == 0) throw new FormActionException(FormStrings.Form_Run_PortMissing);
        var serial = Services.Serial ?? throw new FormActionException(FormStrings.Form_Run_SerialUnavailable);
        return serial.Open(settings);
    }

    private Task SendSerial(FormAction action, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var connection = OpenSerial(SerialSettings(action));
        connection.Write(EncodingOf(Raw(action, "encoding")).GetBytes(Text(action, "data")));
        return Task.CompletedTask;
    }

    private async Task ReadSerialAsync(FormAction action, CancellationToken ct)
    {
        var encoding = EncodingOf(Raw(action, "encoding"));
        string text;
        using (var connection = OpenSerial(SerialSettings(action)))
        {
            if (Text(action, "initData") is { Length: > 0 } init) connection.Write(encoding.GetBytes(init));
            var wait = TimeSpan.FromMilliseconds(Math.Clamp(Number(action, "waitMs"), 0, 600_000));
            text = encoding.GetString(connection.Read(wait, ct));
        }
        await SetAsync(Raw(action, "variable"), SerialFilter(text, SpecialCharacters.Decode(Raw(action, "filterStart")), SpecialCharacters.Decode(Raw(action, "filterEnd"))), ct).ConfigureAwait(false);
    }

    /// <summary>Filter der seriellen Daten: ab dem Starttext bis vor den Endtext (leer = Anfang bzw. Ende).</summary>
    internal static string SerialFilter(string text, string start, string end)
    {
        if (start.Length > 0)
        {
            int at = text.IndexOf(start, StringComparison.Ordinal);
            if (at < 0) return "";
            text = text[(at + start.Length)..];
        }
        if (end.Length > 0)
        {
            int at = text.IndexOf(end, StringComparison.Ordinal);
            if (at >= 0) text = text[..at];
        }
        return text;
    }

    // ================= SQL =================

    private DatabaseSource SqlDatabase(FormAction action)
    {
        string name = Raw(action, "database");
        var state = session.Database(name) ?? throw new FormActionException(Format(FormStrings.Form_Run_DatabaseUnknown, name));
        if (!DatabaseConnector.IsSql(state.Source.Kind)) throw new FormActionException(Format(FormStrings.Form_Run_NotSqlDatabase, name));
        return state.Source;
    }

    /// <summary>
    /// SQL mit Platzhaltern: jeder Platzhalter wird ein Parameter (<c>@p0</c> bzw. <c>?</c>), nie in den SQL-Text eingesetzt.
    /// </summary>
    internal static SqlQuery Parameterize(string sql, IReadOnlyDictionary<string, string> values, SqlDialect dialect)
    {
        var template = Template.Parse(sql);
        if (template.Error is { } error) throw new FormActionException(error);
        var text = new StringBuilder();
        var parameters = new List<SqlParameterValue>();
        foreach (var part in template.Parts)
        {
            if (!part.IsPlaceholder)
            {
                text.Append(part.Text);
                continue;
            }
            if (!values.TryGetValue(part.Text, out var value))
                throw new FormActionException(string.Format(CultureInfo.CurrentCulture, Strings.Core_Template_UnknownName, part.Text));
            string name = (dialect.ParameterPrefix ?? "@") + "p" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            text.Append(dialect.NamedParameters ? name : "?");
            parameters.Add(new SqlParameterValue(name, value));
        }
        return new SqlQuery(text.ToString(), parameters);
    }

    private async Task ExecuteSqlAsync(FormAction action, CancellationToken ct)
    {
        var source = SqlDatabase(action);
        string sql = Raw(action, "sql");
        if (sql.Trim().Length == 0) throw new FormActionException(FormStrings.Form_Run_SqlMissing);
        bool query = Raw(action, "mode") == "query";
        long retries = Math.Clamp(Number(action, "retries"), 0, 100);
        var interval = TimeSpan.FromMilliseconds(Math.Clamp(Number(action, "retryIntervalMs"), 0, 60_000));
        var timeout = TimeSpan.FromSeconds(Math.Clamp(Number(action, "timeoutSeconds"), 1, 3600));
        for (long attempt = 0; ; attempt++)
        {
            try
            {
                string result = await Task.Run(() => RunSql(source, sql, query, timeout, ct), ct).ConfigureAwait(false);
                if (Raw(action, "resultVariable") is { Length: > 0 } variable) await SetAsync(variable, result, ct).ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (attempt < retries && ex is DatabaseException or DbException)
            {
                session.Log(FormTraceKind.Warning, Format(FormStrings.Form_Run_Retry, NameOf(action), attempt + 1, Message(ex)), action.Id, 0);
                await Task.Delay(interval, ct).ConfigureAwait(false);
            }
            catch (DbException ex)
            {
                throw new FormActionException(Format(FormStrings.Form_Run_SqlFailed, ex.Message));
            }
        }
    }

    private string RunSql(DatabaseSource source, string sql, bool query, TimeSpan timeout, CancellationToken ct)
    {
        using var connection = DatabaseConnector.Open(source, DatabaseContextFor(), ct, writable: !query);
        var prepared = Parameterize(sql, session.Snapshot(context), DatabaseConnector.DialectOf(source, connection));
        if (query)
        {
            var records = DatabaseConnector.Query(connection, source, prepared, DatabaseContextFor(), 10_000, ct);
            if (records.Count == 1 && records.Columns.Count == 1) return records.Value(0, 0) ?? "";
            var lines = new List<string> { VariableData.Line(records.Columns, ',') };
            for (int r = 0; r < records.Count; r++)
                lines.Add(VariableData.Line(Enumerable.Range(0, records.Columns.Count).Select(c => records.Value(r, c) ?? ""), ','));
            return string.Join('\n', lines);
        }
        using var command = connection.CreateCommand();
        command.CommandText = prepared.Text;
        command.CommandTimeout = Math.Max(1, (int)Math.Ceiling(timeout.TotalSeconds));
        foreach (var parameter in prepared.Parameters)
        {
            var p = command.CreateParameter();
            p.ParameterName = parameter.Name;
            p.Value = parameter.Value ?? DBNull.Value;
            command.Parameters.Add(p);
        }
        using var registration = ct.Register(() =>
        {
            try { command.Cancel(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { System.Diagnostics.Trace.TraceWarning($"Plakette: Abbruch der SQL-Anweisung: {ex.GetType().Name}"); }
        });
        return command.ExecuteNonQuery().ToString(CultureInfo.InvariantCulture);
    }

    private DatabaseContext DatabaseContextFor()
    {
        var context0 = Services.Databases;
        if (session.DocumentPath is not { } path || context0.LabelFolder is not null) return context0;
        return new DatabaseContext
        {
            LabelFolder = Path.GetDirectoryName(Path.GetFullPath(path)), Logins = context0.Logins, AllowRemote = context0.AllowRemote,
            AllowCustomQueries = context0.AllowCustomQueries, AllowUnencrypted = context0.AllowUnencrypted,
            ConfirmedTargets = context0.ConfirmedTargets, ConnectTimeout = context0.ConnectTimeout, CommandTimeout = context0.CommandTimeout,
            MaxRecords = context0.MaxRecords, Culture = context0.Culture, DataSources = context0.DataSources,
        };
    }

    /// <summary>Feste SQL-Anweisung (FO-261): Feld eines Datensatzes setzen oder Datensatz löschen, Werte als Parameter.</summary>
    private async Task ExecuteTriggerSqlAsync(FormAction action, CancellationToken ct)
    {
        var source = SqlDatabase(action);
        string table = Raw(action, "table").Trim(), schema = Raw(action, "schema").Trim(), field = Raw(action, "field").Trim(), key = Raw(action, "keyField").Trim();
        if (table.Length == 0 || key.Length == 0 || (Raw(action, "kind") == "updateField" && field.Length == 0)) throw new FormActionException(FormStrings.Form_Run_SqlMissing);
        string value = Text(action, "value"), keyValue = Text(action, "keyValue");
        await Task.Run(() =>
        {
            using var connection = DatabaseConnector.Open(source, DatabaseContextFor(), ct, writable: true);
            var dialect = DatabaseConnector.DialectOf(source, connection);
            string target = (schema.Length > 0 ? dialect.Quote(schema) + "." : "") + dialect.Quote(table);
            string P(int n) => dialect.NamedParameters ? (dialect.ParameterPrefix ?? "@") + "p" + n.ToString(CultureInfo.InvariantCulture) : "?";
            using var command = connection.CreateCommand();
            var values = new List<string>();
            if (Raw(action, "kind") == "deleteRecord")
            {
                command.CommandText = "DELETE FROM " + target + " WHERE " + dialect.Quote(key) + " = " + P(0);
                values.Add(keyValue);
            }
            else
            {
                command.CommandText = "UPDATE " + target + " SET " + dialect.Quote(field) + " = " + P(0) + " WHERE " + dialect.Quote(key) + " = " + P(1);
                values.Add(value);
                values.Add(keyValue);
            }
            for (int i = 0; i < values.Count; i++)
            {
                var p = command.CreateParameter();
                p.ParameterName = P(i);
                p.Value = values[i];
                command.Parameters.Add(p);
            }
            try
            {
                command.ExecuteNonQuery();
            }
            catch (DbException ex)
            {
                throw new FormActionException(Format(FormStrings.Form_Run_SqlFailed, ex.Message));
            }
        }, ct).ConfigureAwait(false);
    }
}
