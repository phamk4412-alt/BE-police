namespace PoliceBackend.Services;

// Render's free plan puts the service to sleep after 15 minutes without traffic, and the first
// request after that waits about a minute. When RENDER_EXTERNAL_URL is set (Render sets it), this
// calls the service's own public address every 10 minutes so it stays awake.
public sealed class KeepAwakeService(IConfiguration configuration, ILogger<KeepAwakeService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var baseUrl = configuration["KEEP_AWAKE_URL"] ?? configuration["RENDER_EXTERNAL_URL"];
        if (string.IsNullOrWhiteSpace(baseUrl) || configuration["KEEP_AWAKE"] == "false")
        {
            return;
        }

        var target = new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), "privacy.html");
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var response = await client.GetAsync(target, stoppingToken);
                logger.LogDebug("Keep-awake ping {Url}: {Status}", target, (int)response.StatusCode);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogInformation("Keep-awake ping failed: {Message}", ex.Message);
            }
        }
    }
}
