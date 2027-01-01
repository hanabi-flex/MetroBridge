using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace MetroBridge.App.Controls;

public enum NotchState { Off, Passed, Current, Emergency }

/// <summary>One handle position or button, lit when the controller reports it.</summary>
public sealed partial class NotchCell : UserControl
{
    private NotchState state;

    public NotchCell()
    {
        InitializeComponent();
        App.Strings.PropertyChanged += (sender, e) => UpdateName();
    }

    public string Text
    {
        get => NormalText.Text;
        set { NormalText.Text = CurrentText.Text = value; UpdateName(); }
    }

    public NotchState State
    {
        get => state;
        set
        {
            if (state == value) return;
            state = value;
            bool lit = value is NotchState.Current or NotchState.Emergency;
            PassedFill.Opacity = value == NotchState.Passed ? 0.25 : 0;
            CurrentFill.Opacity = value == NotchState.Current ? 1 : 0;
            EmergencyFill.Opacity = value == NotchState.Emergency ? 1 : 0;
            CurrentText.Opacity = lit ? 1 : 0;
            NormalText.Opacity = lit ? 0 : 1;
            UpdateName();
        }
    }

    private void UpdateName() => AutomationProperties.SetName(this, state is NotchState.Current or NotchState.Emergency ? App.Strings.Format("notch.current", ("name", Text)) : Text);
}
