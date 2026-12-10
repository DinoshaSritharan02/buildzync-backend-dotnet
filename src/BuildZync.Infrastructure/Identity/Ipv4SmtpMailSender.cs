using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace BuildZync.Infrastructure.Identity;

/// <summary>
/// IPv4-prioritized SMTP client that avoids System.Net.Mail.SmtpClient's multi-second
/// IPv6 connect stalls on hosts with broken IPv6 routes while keeping strict TLS host validation.
/// </summary>
internal static class Ipv4SmtpMailSender
{
    public static async Task SendAsync(
        string host,
        int port,
        bool enableSsl,
        string? username,
        string? password,
        string fromAddress,
        string fromName,
        string toAddress,
        string toName,
        string subject,
        string plainText,
        string htmlBody,
        TimeSpan connectTimeoutPerAddress,
        CancellationToken cancellationToken)
    {
        using var tcp = await ConnectPreferredAddressAsync(host, port, connectTimeoutPerAddress, cancellationToken)
            .ConfigureAwait(false);

        Stream activeStream = tcp.GetStream();
        try
        {
            var ehloDomain = "buildzync.local";
            var implicitTls = enableSsl && port == 465;

            if (implicitTls)
            {
                var ssl = new SslStream(activeStream, leaveInnerStreamOpen: false);
                activeStream = ssl;
                await ssl.AuthenticateAsClientAsync(
                    new SslClientAuthenticationOptions { TargetHost = host },
                    cancellationToken).ConfigureAwait(false);
            }

            var reader = CreateReader(activeStream);
            var writer = CreateWriter(activeStream);

            await ExpectCodeAsync(reader, 220, "SMTP greeting", cancellationToken).ConfigureAwait(false);
            var capabilities = await SendEhloAsync(writer, reader, ehloDomain, cancellationToken).ConfigureAwait(false);

            if (enableSsl && !implicitTls)
            {
                await SendCommandAsync(writer, reader, "STARTTLS", 220, cancellationToken).ConfigureAwait(false);
                var ssl = new SslStream(activeStream, leaveInnerStreamOpen: false);
                activeStream = ssl;
                await ssl.AuthenticateAsClientAsync(
                    new SslClientAuthenticationOptions { TargetHost = host },
                    cancellationToken).ConfigureAwait(false);

                reader = CreateReader(activeStream);
                writer = CreateWriter(activeStream);
                capabilities = await SendEhloAsync(writer, reader, ehloDomain, cancellationToken).ConfigureAwait(false);
            }

            if (!string.IsNullOrWhiteSpace(username) && !string.IsNullOrWhiteSpace(password))
            {
                await AuthenticateAsync(writer, reader, capabilities, username, password, cancellationToken)
                    .ConfigureAwait(false);
            }

            var safeFromAddress = SanitizeHeaderValue(fromAddress);
            var safeToAddress = SanitizeHeaderValue(toAddress);

            await SendCommandAsync(writer, reader, $"MAIL FROM:<{safeFromAddress}>", 250, cancellationToken).ConfigureAwait(false);
            await SendCommandAsync(writer, reader, $"RCPT TO:<{safeToAddress}>", 250, cancellationToken).ConfigureAwait(false);
            await SendCommandAsync(writer, reader, "DATA", 354, cancellationToken).ConfigureAwait(false);

            var mimePayload = BuildMimePayload(
                host,
                safeFromAddress,
                SanitizeHeaderValue(fromName),
                safeToAddress,
                SanitizeHeaderValue(toName),
                SanitizeHeaderValue(subject),
                plainText,
                htmlBody);

            await writer.WriteAsync(mimePayload).ConfigureAwait(false);
            await writer.WriteAsync("\r\n.\r\n").ConfigureAwait(false);
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            await ExpectCodeAsync(reader, 250, "SMTP DATA termination", cancellationToken).ConfigureAwait(false);

            try
            {
                await writer.WriteLineAsync("QUIT").ConfigureAwait(false);
                await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort QUIT after message acceptance.
            }
        }
        finally
        {
            await activeStream.DisposeAsync().ConfigureAwait(false);
        }
    }

    internal static string BuildMimePayload(
        string host,
        string fromAddress,
        string fromName,
        string toAddress,
        string toName,
        string subject,
        string plainText,
        string htmlBody)
    {
        var boundary = $"bz_{Guid.NewGuid():N}";
        var messageIdHost = host.Contains('.') ? host : "buildzync.local";
        var encodedSubject = EncodeHeaderText(subject);
        var encodedFrom = string.IsNullOrWhiteSpace(fromName)
            ? $"<{fromAddress}>"
            : $"{EncodeHeaderText(fromName)} <{fromAddress}>";
        var encodedTo = string.IsNullOrWhiteSpace(toName)
            ? $"<{toAddress}>"
            : $"{EncodeHeaderText(toName)} <{toAddress}>";

        var plainBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(plainText), Base64FormattingOptions.InsertLineBreaks);
        var htmlBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(htmlBody), Base64FormattingOptions.InsertLineBreaks);

        var sb = new StringBuilder(1024);
        sb.Append("From: ").Append(encodedFrom).Append("\r\n");
        sb.Append("To: ").Append(encodedTo).Append("\r\n");
        sb.Append("Subject: ").Append(encodedSubject).Append("\r\n");
        sb.Append("Date: ").Append(DateTimeOffset.UtcNow.ToString("r")).Append("\r\n");
        sb.Append("Message-ID: <").Append(Guid.NewGuid().ToString("N")).Append('@').Append(messageIdHost).Append(">\r\n");
        sb.Append("X-Entity-Ref-ID: ").Append(Guid.NewGuid().ToString("N")).Append("\r\n");
        sb.Append("MIME-Version: 1.0\r\n");
        sb.Append("Content-Type: multipart/alternative; boundary=\"").Append(boundary).Append("\"\r\n");
        sb.Append("\r\n");
        sb.Append("--").Append(boundary).Append("\r\n");
        sb.Append("Content-Type: text/plain; charset=utf-8\r\n");
        sb.Append("Content-Transfer-Encoding: base64\r\n");
        sb.Append("\r\n");
        sb.Append(plainBase64).Append("\r\n");
        sb.Append("--").Append(boundary).Append("\r\n");
        sb.Append("Content-Type: text/html; charset=utf-8\r\n");
        sb.Append("Content-Transfer-Encoding: base64\r\n");
        sb.Append("\r\n");
        sb.Append(htmlBase64).Append("\r\n");
        sb.Append("--").Append(boundary).Append("--");
        return sb.ToString();
    }

    private static async Task<TcpClient> ConnectPreferredAddressAsync(
        string host,
        int port,
        TimeSpan connectTimeoutPerAddress,
        CancellationToken cancellationToken)
    {
        IPAddress[] addresses;
        if (IPAddress.TryParse(host, out var literalIp))
        {
            addresses = [literalIp];
        }
        else
        {
            var resolved = await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
            addresses = resolved
                .OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
                .ToArray();
        }

        if (addresses.Length == 0)
        {
            throw new InvalidOperationException($"DNS returned no addresses for SMTP host {host}.");
        }

        Exception? lastException = null;
        foreach (var address in addresses)
        {
            var client = new TcpClient(address.AddressFamily);
            try
            {
                using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                connectCts.CancelAfter(connectTimeoutPerAddress);
                await client.ConnectAsync(address, port, connectCts.Token).ConfigureAwait(false);
                return client;
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                lastException = ex;
                client.Dispose();
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        throw new InvalidOperationException(
            $"Unable to establish TCP connection to SMTP host {host}:{port}.",
            lastException);
    }

    private static async Task<string> SendEhloAsync(
        StreamWriter writer,
        StreamReader reader,
        string domain,
        CancellationToken cancellationToken)
    {
        await writer.WriteLineAsync($"EHLO {domain}").ConfigureAwait(false);
        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        var (code, response) = await ReadReplyAsync(reader, cancellationToken).ConfigureAwait(false);
        if (code != 250)
        {
            throw new InvalidOperationException($"SMTP EHLO failed ({code}): {response}");
        }

        return response;
    }

    private static async Task AuthenticateAsync(
        StreamWriter writer,
        StreamReader reader,
        string capabilities,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var supportsLoginOnly = !capabilities.Contains("PLAIN", StringComparison.OrdinalIgnoreCase)
            && capabilities.Contains("LOGIN", StringComparison.OrdinalIgnoreCase);

        if (!supportsLoginOnly)
        {
            var rawAuth = $"\0{username}\0{password}";
            var base64Auth = Convert.ToBase64String(Encoding.UTF8.GetBytes(rawAuth));
            await SendCommandAsync(writer, reader, $"AUTH PLAIN {base64Auth}", 235, cancellationToken).ConfigureAwait(false);
            return;
        }

        await SendCommandAsync(writer, reader, "AUTH LOGIN", 334, cancellationToken).ConfigureAwait(false);
        await SendCommandAsync(writer, reader, Convert.ToBase64String(Encoding.UTF8.GetBytes(username)), 334, cancellationToken)
            .ConfigureAwait(false);
        await SendCommandAsync(writer, reader, Convert.ToBase64String(Encoding.UTF8.GetBytes(password)), 235, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task SendCommandAsync(
        StreamWriter writer,
        StreamReader reader,
        string command,
        int expectedCode,
        CancellationToken cancellationToken)
    {
        await writer.WriteLineAsync(command).ConfigureAwait(false);
        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        await ExpectCodeAsync(reader, expectedCode, command.Split(' ')[0], cancellationToken).ConfigureAwait(false);
    }

    private static async Task ExpectCodeAsync(
        StreamReader reader,
        int expectedCode,
        string operation,
        CancellationToken cancellationToken)
    {
        var (code, response) = await ReadReplyAsync(reader, cancellationToken).ConfigureAwait(false);
        if (code != expectedCode)
        {
            throw new InvalidOperationException($"{operation} failed with SMTP {code} (expected {expectedCode}): {response}");
        }
    }

    private static async Task<(int Code, string FullResponse)> ReadReplyAsync(
        StreamReader reader,
        CancellationToken cancellationToken)
    {
        var lines = new List<string>();
        while (true)
        {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("SMTP server closed the connection unexpectedly.");
            lines.Add(line);

            if (line.Length < 4 || line[3] != '-')
            {
                var code = line.Length >= 3 && int.TryParse(line.AsSpan(0, 3), out var parsed)
                    ? parsed
                    : 0;
                return (code, string.Join(" | ", lines));
            }
        }
    }

    private static StreamReader CreateReader(Stream stream) =>
        new(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);

    private static StreamWriter CreateWriter(Stream stream) =>
        new(stream, Encoding.ASCII, bufferSize: 4096, leaveOpen: true) { NewLine = "\r\n" };

    private static string SanitizeHeaderValue(string value) =>
        value.Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal)
            .Trim();

    private static string EncodeHeaderText(string value)
    {
        if (value.All(c => c >= 32 && c <= 126))
        {
            return value;
        }

        return $"=?UTF-8?B?{Convert.ToBase64String(Encoding.UTF8.GetBytes(value))}?=";
    }
}
