using H1Stats.Core.Configuration;
using H1Stats.Core.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace H1Stats.Infrastructure.Pbs;

/// <summary>
/// Keeps the local PBS data current: when the API starts, and then every 12 hours, it checks the PBS schedule
/// and downloads the new one if the monthly schedule has changed. Does nothing without a subscription key.
/// </summary>
public sealed class PbsRefreshHostedService : BackgroundService
{
    private readonly IPbsService _pbs;
    private readonly PbsSettings _settings;
    private readonly ILogger<PbsRefreshHostedService> _log;

    public PbsRefreshHostedService(IPbsService pbs, PbsSettings settings, ILogger<PbsRefreshHostedService> log)
    {
        _pbs = pbs;
        _settings = settings;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_settings.IsConfigured || !_settings.AutoRefresh)
            return;

        try
        {
            // Let the API finish starting before the first (slow) download.
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await _pbs.EnsureCurrentAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.LogWarning(ex, "PBS refresh check failed");
                }
                await Task.Delay(TimeSpan.FromHours(12), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
    }
}
