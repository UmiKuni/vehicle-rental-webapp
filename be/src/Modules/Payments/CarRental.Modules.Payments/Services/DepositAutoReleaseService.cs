using CarRental.BuildingBlocks.Redis;
using CarRental.Modules.Payments.Data.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CarRental.Modules.Payments.Services;

internal sealed class DepositAutoReleaseService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LeaderLockTtl = TimeSpan.FromMinutes(4);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _clock;
    private readonly ILogger<DepositAutoReleaseService> _logger;
    private readonly IDistributedLockProvider _lockProvider;

    public DepositAutoReleaseService(
        IServiceScopeFactory scopeFactory,
        TimeProvider clock,
        ILogger<DepositAutoReleaseService> logger,
        IDistributedLockProvider? lockProvider = null)
    {
        _scopeFactory = scopeFactory;
        _clock = clock;
        _logger = logger;
        _lockProvider = lockProvider ?? new InMemoryDistributedLockProvider(clock);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Interval, _clock, stoppingToken);
                await ReleaseDueDepositsOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while auto-releasing due security deposits.");
            }
        }
    }

    public async Task<int> ReleaseDueDepositsOnceAsync(CancellationToken ct = default)
    {
        await using var leaderLock = await _lockProvider.TryAcquireAsync(
            "lock:job:deposit-auto-release",
            LeaderLockTtl,
            TimeSpan.Zero,
            failOpen: false,
            ct);

        if (leaderLock is null)
            return 0;

        using var scope = _scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IPaymentsRepository>();
        var paymentsService = scope.ServiceProvider.GetRequiredService<PaymentsApiService>();

        var now = _clock.GetUtcNow();
        var dueDepositIds = await repository.GetDueDepositIdsForReleaseAsync(now, 50, ct);

        var releasedCount = 0;
        foreach (var depositId in dueDepositIds)
        {
            var result = await paymentsService.AutoReleaseDepositAsync(depositId, ct);
            if (result.IsSuccess)
            {
                releasedCount++;
            }
            else
            {
                _logger.LogWarning(
                    "Failed to auto-release Deposit {DepositId}: {ErrorCode} {ErrorMessage}",
                    depositId,
                    result.Error.Code,
                    result.Error.Message);
            }
        }

        if (releasedCount > 0)
            _logger.LogInformation("Auto-released {ReleasedDepositCount} due security deposit(s).", releasedCount);

        return releasedCount;
    }
}
