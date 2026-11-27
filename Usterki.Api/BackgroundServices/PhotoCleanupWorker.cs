using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Usterki.Infrastructure.Storage;

namespace Usterki.Api.BackgroundServices;

public sealed class PhotoCleanupWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly PhotoCleanupOptions _options;
    private readonly ILogger<PhotoCleanupWorker> _logger;

    public PhotoCleanupWorker(
        IServiceScopeFactory scopeFactory,
        IOptions<PhotoCleanupOptions> options,
        ILogger<PhotoCleanupWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope =
                    _scopeFactory.CreateAsyncScope();

                var service = scope.ServiceProvider
                    .GetRequiredService<PhotoCleanupService>();

                var result = await service.RunOnceAsync(stoppingToken);

                _logger.LogInformation(
                    "Sprzątanie zdjęć: Scanned={Scanned}, " +
                    "Referenced={Referenced}, Eligible={Eligible}, " +
                    "Deleted={Deleted}, Failed={Failed}, " +
                    "Busy={Busy}, DryRun={DryRun}",
                    result.Scanned,
                    result.Referenced,
                    result.Eligible,
                    result.Deleted,
                    result.Failed,
                    result.Busy,
                    _options.DryRun);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "Przerwano przebieg sprzątania zdjęć.");
            }

            try
            {
                await Task.Delay(
                    TimeSpan.FromMinutes(_options.IntervalMinutes),
                    stoppingToken);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }
}