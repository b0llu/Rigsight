using System.Windows;
using CommunityToolkit.Mvvm.Input;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.Stability;
using Rigsight.Services;

namespace Rigsight.ViewModels;

// RigSight's background agent off, and why (1.24): after repeated crashes the sidebar's card says so, with its logs to copy,
// and Home says since when nothing has been recorded. The agent's own record (AgentRuns) and Windows' say what happened.
public sealed partial class ShellViewModel
{
    /// <summary>The agent's crashes while it's off: what the sidebar's card says instead of "not running"; null otherwise.</summary>
    public AgentCrashes? AgentCrashing { get => _agentCrashing; private set { if (SetProperty(ref _agentCrashing, value)) AgentCardMoved(); } }
    private AgentCrashes? _agentCrashing;

    /// <summary>The agent is off after crashing (the card has Copy logs, and its own words).</summary>
    public bool IsAgentCrashing => AgentCrashing is not null && !IsConnected;

    /// <summary>The sidebar card's heading, and its icon's hover in the narrow sidebar.</summary>
    public string AgentCardTitle => AgentOutOfDate ? Lang.T("Background agent is another version")
        : IsConnected ? Lang.T("RigSight is running without admin rights")
        : AgentCrashing is { } c ? AgentWords.CardTitle(c)
        : Lang.T("RigSight's background agent isn't running");

    private void AgentCardMoved()
    {
        OnPropertyChanged(nameof(IsAgentCrashing));
        OnPropertyChanged(nameof(AgentCardTitle));
        OnPropertyChanged(nameof(AgentHint));
    }

    /// <summary>"Copy logs" on the card: the same report as Settings, About's Copy.</summary>
    [RelayCommand]
    private void CopyAgentLogs() => SettingsPage.CopyProblemReportCommand.Execute(null);

    /// <summary>The button's words: its name, and for a moment after a press what happened ("Copied"), as Settings' own says it.</summary>
    public string AgentCopyText => SettingsPage.CopyLogsText is { } said && said != Lang.T("Copy") ? said : Lang.T("Copy logs");

    /// <summary>Called once, when the pages are made: Home, the bell and Settings' Sensors tab hear of the agent's state.</summary>
    private void FollowAgent()
    {
        Home.NavigateTo = Navigate;
        Home.OpenSensors = () => { SettingsPage.Tab = StandardAccount ? "admin" : "sensors"; CurrentPage = "settings"; };
        Notices.Connected = () => IsConnected;
        Notices.PreviewCard = () => _client.SendCommand("preview-notification", "working");
        SettingsPage.FollowSensors(Live, StartAgentCommand);
        SettingsPage.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SettingsViewModel.CopyLogsText)) OnPropertyChanged(nameof(AgentCopyText)); };
        SettingsPage.SensorsShown(CurrentPage == "settings");
        Live.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LiveData.Tick) && IsConnected) _lastTick = DateTime.Now; };
        PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(IsConnected) or nameof(AgentPending):
                    AgentCardMoved();
                    AgentStateMoved();
                    if (e.PropertyName == nameof(IsConnected)) Notices.ConnectionMoved();
                    SettingsPage.AgentMoved(IsConnected, AgentPending);
                    break;
                case nameof(AgentIsAdmin) or nameof(StandardAccount) or nameof(AgentOutOfDate):
                    AgentCardMoved();
                    SettingsPage.AgentMoved(IsConnected, AgentPending);
                    break;
                case nameof(CurrentPage):
                    SettingsPage.SensorsShown(CurrentPage == "settings");
                    break;
            }
        };
    }

    private int _agentStateRead;

    /// <summary>The agent is back, or is off after all: since when, and whether it crashed (read off the window's thread).</summary>
    private void AgentStateMoved()
    {
        int id = ++_agentStateRead;
        if (IsConnected || AgentPending)
        {
            if (IsConnected) { AgentCrashing = null; Live.StoppedAt = null; }
            return;
        }
        var now = DateTime.Now;
        var lastTick = _lastTick;
        _ = Read();

        async Task Read()
        {
            // The last minute on record ends a minute after its time; a tick this window got may be newer than it.
            long? minute = await Reports.QueryAsync((db, _) => db.LastMinuteBefore(TimeUtil.NowUnix() + 60));
            DateTime? stopped = minute is { } m ? TimeUtil.FromUnix(m + 60) : null;
            if (lastTick is { } t && (stopped is null || t > stopped)) stopped = t;
            if (stopped > now) stopped = now;
            var crashes = await Task.Run(() => CrashesWhileOff(now, stopped));
            if (id != _agentStateRead || IsConnected) return;
            AgentCrashing = crashes;
            // As it says where it crashed: at that moment, not at the end of the minute after it.
            Live.StoppedAt = crashes is { } c && stopped is { } s && c.Last < s && s - c.Last < TimeSpan.FromMinutes(2) ? c.Last : stopped;
            if (crashes is not null) Log.Write("agent", $"RigSight's background agent is off after {crashes.Count} crash(es), the last at {crashes.Last:yyyy-MM-dd HH:mm:ss}");
        }
    }

    /// <summary>The time of the last readings this window got from the agent.</summary>
    private DateTime? _lastTick;

    /// <summary>Set by the tests: the agent's crashes, without reading Windows' log.</summary>
    internal Func<DateTime, AgentCrashes?>? CrashesForTest { get; set; }

    private AgentCrashes? CrashesWhileOff(DateTime now, DateTime? lastSeen)
    {
        if (CrashesForTest is { } told) return told(now);
        var runs = AgentRuns.Read(RigsightPaths.DataDir);
        if (runs.Count == 0) return null;
        if (runs[^1] is { How: AgentEnd.Running } last)
        {
            var (end, how) = AgentRuns.Judge(last, now, AgentRuns.CrashTimes(last.Start, RigsightPaths.Sibling(RigsightPaths.AgentExe)), lastSeen, AgentRuns.PcStarted(now));
            runs[^1] = last with { End = end, How = how };
        }
        // Off since a crash of today or so: an old one says nothing about why it's off now.
        return AgentRuns.Recent(runs, now, running: false) is { } found && runs[^1].How == AgentEnd.Crashed ? found : null;
    }
}
