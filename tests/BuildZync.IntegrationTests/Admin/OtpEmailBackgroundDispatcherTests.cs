using System.Net;
using System.Net.Sockets;
using System.Text;
using BuildZync.Application.Identity.Onboarding;
using BuildZync.Infrastructure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace BuildZync.IntegrationTests.Admin;

[Trait("Stakeholder", "Admin")]
public sealed class OtpEmailBackgroundDispatcherTests
{
    private sealed class RecordingQueue : IOtpEmailBackgroundQueue
    {
        public List<Func<CancellationToken, Task>> WorkItems { get; } = [];

        public bool TryEnqueue(Func<CancellationToken, Task> sendWorkItem)
        {
            WorkItems.Add(sendWorkItem);
            return true;
        }
    }

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "BuildZync.IntegrationTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Fact]
    public async Task DevLoggingOtpNotificationSink_enqueues_configured_mfa_email_without_blocking_request()
    {
        var queue = new RecordingQueue();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["BuildZync:Email:BrevoApiKey"] = "test-brevo-key",
                ["BuildZync:Email:FromAddress"] = "security@buildzync.test",
            })
            .Build();

        var sink = new DevLoggingOtpNotificationSink(
            NullLogger<DevLoggingOtpNotificationSink>.Instance,
            new StubHostEnvironment(Environments.Production),
            config,
            queue);

        await sink.DeliverChallengeAsync(
            "admin@buildzync.test",
            "Platform Admin",
            "123456",
            OtpNotificationKind.AdminLoginMfa,
            DateTimeOffset.UtcNow.AddMinutes(5));

        Assert.Single(queue.WorkItems);
    }

    [Fact]
    public async Task BackgroundDispatcher_executes_queued_work_and_survives_failed_item()
    {
        var dispatcher = new OtpEmailBackgroundDispatcher(NullLogger<OtpEmailBackgroundDispatcher>.Instance);
        var secondRan = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        await dispatcher.StartAsync(CancellationToken.None);
        try
        {
            Assert.True(dispatcher.TryEnqueue(_ => throw new InvalidOperationException("Simulated transient SMTP error")));
            Assert.True(dispatcher.TryEnqueue(ct =>
            {
                Assert.False(ct.IsCancellationRequested);
                secondRan.TrySetResult(true);
                return Task.CompletedTask;
            }));

            var completed = await Task.WhenAny(secondRan.Task, Task.Delay(TimeSpan.FromSeconds(5)));
            Assert.Same(secondRan.Task, completed);
            Assert.True(await secondRan.Task);
        }
        finally
        {
            await dispatcher.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Ipv4SmtpMailSender_completes_plain_auth_and_mime_data_handshake()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var receivedData = new StringBuilder();
        var serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            await using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };

            await writer.WriteLineAsync("220 localhost ESMTP test");
            while (true)
            {
                var line = await reader.ReadLineAsync();
                if (line is null)
                {
                    break;
                }

                if (line.StartsWith("EHLO ", StringComparison.OrdinalIgnoreCase))
                {
                    await writer.WriteLineAsync("250-localhost");
                    await writer.WriteLineAsync("250 AUTH PLAIN LOGIN");
                }
                else if (line.StartsWith("AUTH PLAIN ", StringComparison.OrdinalIgnoreCase))
                {
                    await writer.WriteLineAsync("235 2.7.0 Accepted");
                }
                else if (line.StartsWith("MAIL FROM:", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("RCPT TO:", StringComparison.OrdinalIgnoreCase))
                {
                    await writer.WriteLineAsync("250 OK");
                }
                else if (string.Equals(line, "DATA", StringComparison.OrdinalIgnoreCase))
                {
                    await writer.WriteLineAsync("354 Start mail input");
                    while (true)
                    {
                        var dataLine = await reader.ReadLineAsync();
                        if (dataLine is null || dataLine == ".")
                        {
                            break;
                        }

                        receivedData.AppendLine(dataLine);
                    }
                    await writer.WriteLineAsync("250 Queued");
                }
                else if (string.Equals(line, "QUIT", StringComparison.OrdinalIgnoreCase))
                {
                    await writer.WriteLineAsync("221 Bye");
                    break;
                }
            }
        });

        await Ipv4SmtpMailSender.SendAsync(
            "127.0.0.1",
            port,
            enableSsl: false,
            username: "sender@buildzync.test",
            password: "app-password",
            fromAddress: "sender@buildzync.test",
            fromName: "BuildZync",
            toAddress: "admin@buildzync.test",
            toName: "Platform Admin",
            subject: "BuildZync Platform Admin MFA Code",
            plainText: "Code: 654321",
            htmlBody: "<p>Code: 654321</p>",
            connectTimeoutPerAddress: TimeSpan.FromSeconds(3),
            cancellationToken: CancellationToken.None);

        await serverTask;
        var rawMime = receivedData.ToString();
        Assert.Contains("Subject: BuildZync Platform Admin MFA Code", rawMime);
        Assert.Contains("X-Entity-Ref-ID: ", rawMime);
        Assert.Contains("Content-Type: multipart/alternative", rawMime);
        Assert.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes("Code: 654321")), rawMime);
    }
}
