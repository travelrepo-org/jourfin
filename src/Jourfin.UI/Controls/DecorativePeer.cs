using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace Jourfin.UI;

/// <summary>
/// Hides an element's inner parts from screen readers. Avalonia's Linux bridge names unnamed elements after their
/// class ("Border", "Icon"), so decorations also report an empty class name.
/// </summary>
public sealed class DecorativePeer(Control owner) : ControlAutomationPeer(owner)
{
    private bool Named => !string.IsNullOrWhiteSpace(AutomationProperties.GetName(Owner));
    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore() => null;
    protected override string GetClassNameCore() => "";
    protected override AutomationControlType GetAutomationControlTypeCore() => Named ? AutomationControlType.Image : AutomationControlType.None;
    protected override bool IsControlElementCore() => Named;
    protected override bool IsContentElementCore() => Named;
}
