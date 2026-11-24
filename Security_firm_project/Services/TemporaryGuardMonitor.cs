using Security_firm_project.Data;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Hourly background pass (same pattern as HandoverMonitor): temporary guard requests whose end date is tomorrow or earlier and that
    /// still have guards on loan get ONE "Temporary guards due back" alert for Ops (admin bell + ops admins). The Ops dashboard runs the same
    /// check on load (<see cref="GuardAllocationService.SendDueRemindersAsync"/>), so a missed pass is caught. Runs without an HTTP context,
    /// so the tenant filters are open; every row carries its OrganizationId.
    /// </summary>
    public class TemporaryGuardMonitor : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<TemporaryGuardMonitor> _logger;

        public TemporaryGuardMonitor(IServiceScopeFactory scopes, ILogger<TemporaryGuardMonitor> logger)
        {
            _scopes = scopes; _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(90), stoppingToken); } catch (OperationCanceledException) { return; }
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<Security_firm_projectContext>();
                    var n = await GuardAllocationService.SendDueRemindersAsync(db, null, stoppingToken);
                    if (n > 0) _logger.LogInformation("Temporary guard monitor: {Count} due-back reminder(s) sent", n);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogWarning(ex, "Temporary guard monitor pass failed"); }
                try { await Task.Delay(TimeSpan.FromHours(1), stoppingToken); } catch (OperationCanceledException) { return; }
            }
        }
    }
}
