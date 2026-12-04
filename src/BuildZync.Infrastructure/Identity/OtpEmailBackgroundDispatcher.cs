using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BuildZync.Infrastructure.Identity;

/// <summary>
/// Queues outbound OTP and staff invitation email work items so auth endpoints respond
/// without waiting on external SMTP or HTTP email provider round-trips.
/// </summary>
public interface IOtpEmailBackgroundQueue
{
    bool TryEnqueue(Func<CancellationToken, Task> sendWorkItem);
}

public sealed class OtpEmailBackgroundDispatcher(
    ILogger<OtpEmailBackgroundDispatcher> logger) : BackgroundService, IOtpEmailBackgroundQueue
{
    private readonly Channel<Func<CancellationToken, Task>> _channel = Channel.CreateBounded<Func<CancellationToken, Task>>(
        new BoundedChannelOptions(512)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
        });

    public bool TryEnqueue(Func<CancellationToken, Task> sendWorkItem)
    {
        ArgumentNullException.ThrowIfNull(sendWorkItem);
        return _channel.Writer.TryWrite(sendWorkItem);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _channel.Writer.TryComplete();
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (await _channel.Reader.WaitToReadAsync(CancellationToken.None).ConfigureAwait(false))
        {
            while (_channel.Reader.TryRead(out var workItem))
            {
                try
                {
                    using var sendTimeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    await workItem(sendTimeoutCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    // Allow clean shutdown once the current drain times out.
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Background OTP or security notification email dispatch failed.");
                }
            }
        }
    }
}
