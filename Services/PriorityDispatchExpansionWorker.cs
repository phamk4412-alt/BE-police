using Microsoft.AspNetCore.SignalR;
using PoliceBackend.Services.Realtime;

namespace PoliceBackend.Services;

/// <summary>
/// Scheduler nhe quet moi 250ms de ngay khi het 10s doc quyen, tu dong chuyen sang expanded
/// va ban SignalR cho cac Canh sat lan can ma khong can cho client poll.
/// </summary>
public sealed class PriorityDispatchExpansionWorker(
    IncidentPriorityDispatchService dispatchService,
    IHubContext<IncidentHub> hubContext,
    ILogger<PriorityDispatchExpansionWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                var due = dispatchService.DrainDueExpansions();
                if (due.Count == 0) continue;

                foreach (var item in due)
                {
                    try
                    {
                        await hubContext.Clients.Group(IncidentHub.PoliceAllGroup).SendAsync(
                            "PriorityDispatchExpanded",
                            new
                            {
                                incidentId = item.IncidentId,
                                phase = PriorityDispatchPhases.Expanded,
                                dispatchWindowExpiresAt = item.DispatchWindowExpiresAtUtc,
                                serverNow = item.ServerNowUtc,
                                reason = item.Reason,
                            },
                            stoppingToken);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogWarning(ex, "Khong the ban SignalR mo rong uu tien cho vu {IncidentId}.", item.IncidentId);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutdown binh thuong.
        }
    }
}
