namespace Rigsight.ViewModels;

public sealed partial class ShellViewModel
{
    /// <summary>
    /// Latency and Fans are told whether the background agent is there, on its way or not running (1.24): with it not
    /// running, Latency's live part is one plain message, never a spinner that waits for ever.
    /// </summary>
    private void WatchAgentForPages()
    {
        void Tell()
        {
            Latency.SetAgent(IsConnected, AgentPending, IsConnected && !AgentIsAdmin);
            Fans.AgentMissing = !IsConnected && !AgentPending;
        }
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(IsConnected) or nameof(AgentPending) or nameof(AgentIsAdmin)) Tell();
        };
        Tell();
    }
}
