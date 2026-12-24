using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace VentoyToolkitSetup.Wpf.Infrastructure;

/// <summary>
/// Holds the pages that the navigation rail switches between, with no tab strip.
/// A TabControl reports its content to UI Automation through the tab headers, so
/// without them a screen reader found nothing on any page. This reports what is
/// actually on screen instead.
/// </summary>
public sealed class PageHost : TabControl
{
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
}
