using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Rigsight.Controls;

/// <summary>A border the keyboard stops on that a screen reader can say (a plain one has nothing for it to read, whatever its AutomationProperties.Name).</summary>
public sealed class SpokenBorder : Border
{
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(SpokenBorder owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        protected override string GetClassNameCore() => nameof(SpokenBorder);
    }
}
