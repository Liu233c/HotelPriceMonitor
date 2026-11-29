using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;

namespace ctripHotelMonitor.Controls;

public partial class SettingsCardAutomationPeer : ButtonBaseAutomationPeer
{
    public SettingsCardAutomationPeer(SettingsCard owner)
        : base(owner)
    {
    }

    protected override AutomationControlType GetAutomationControlTypeCore()
    {
        if (Owner is SettingsCard settingsCard && settingsCard.IsClickEnabled)
        {
            return AutomationControlType.Button;
        }
        return AutomationControlType.Group;
    }

    protected override string GetClassNameCore()
    {
        return Owner.GetType().Name;
    }

    protected override string GetNameCore()
    {
        if (Owner is SettingsCard owner && owner.IsClickEnabled)
        {
            string name = AutomationProperties.GetName(owner);
            if (!string.IsNullOrEmpty(name))
            {
                return name;
            }
            if (owner.Header is string headerString && !string.IsNullOrEmpty(headerString))
            {
                return headerString;
            }
        }

        return base.GetNameCore();
    }

    protected override object? GetPatternCore(PatternInterface patternInterface)
    {
        if (patternInterface == PatternInterface.Invoke)
        {
            if (Owner is SettingsCard settingsCard && settingsCard.IsClickEnabled)
            {
                return this;
            }
            return null;
        }

        return base.GetPatternCore(patternInterface);
    }
}
