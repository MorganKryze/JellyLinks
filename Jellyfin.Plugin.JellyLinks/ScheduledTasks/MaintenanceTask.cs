using Jellyfin.Plugin.JellyLinks.Maintenance;
using Jellyfin.Plugin.JellyLinks.Notify;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.JellyLinks.ScheduledTasks;

public sealed class MaintenanceTask : IScheduledTask
{
    private readonly MaintenanceRunner _runner;
    private readonly CompletionNotice _completion;
    private readonly ILogger<MaintenanceTask> _log;

    public MaintenanceTask(MaintenanceRunner runner, CompletionNotice completion, ILogger<MaintenanceTask> log)
    {
        _runner = runner;
        _completion = completion;
        _log = log;
    }

    public string Name => "JellyLinks maintenance";
    public string Key => "JellyLinksMaintenance";
    public string Description => "Expires batches, closes idle sessions, folds old sessions into totals, sends missed completion alerts.";
    public string Category => "JellyLinks";

    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var r = _runner.Run();
        var notices = await _completion.CatchUpAsync().ConfigureAwait(false);
        _log.LogInformation("[JellyLinks] maintenance: {Expired} expired, {Interrupted} interrupted, {Abandoned} abandoned, {Purged} purged, {Notices} missed completion alerts sent",
            r.Expired, r.Interrupted, r.Abandoned, r.Purged, notices);
        progress.Report(100);
    }

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
        new[] { new TaskTriggerInfo { Type = TaskTriggerInfoType.DailyTrigger, TimeOfDayTicks = TimeSpan.FromHours(4).Ticks } };
}
