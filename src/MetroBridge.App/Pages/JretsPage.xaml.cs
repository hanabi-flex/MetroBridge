using System;
using System.Collections.Generic;
using System.Linq;
using DevWinUI;
using MetroBridge.App.Services;
using MetroBridge.Jrets;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace MetroBridge.App.Pages;

public sealed partial class JretsPage : Page
{
    private static readonly JretsAction[] Actions = Enum.GetValues<JretsAction>();
    private readonly BridgeService bridge = App.Bridge;
    private readonly Dictionary<string, ComboBox> choices = new();
    private readonly TextBlock physicalHeader, gameHeader;
    private bool loading;

    public JretsPage()
    {
        InitializeComponent();
        foreach (string button in Calibration.Buttons)
        {
            var box = new ComboBox { Width = 320 };
            box.SelectionChanged += OnChanged;
            choices[button] = box;
            ButtonGroup.Items.Add(new SettingsCard { Header = button, Content = box });
        }
        BrakeTable.RowDefinitions.Add(new RowDefinition());
        BrakeTable.RowDefinitions.Add(new RowDefinition());
        physicalHeader = AddRow(0, Calibration.Brake);
        gameHeader = AddRow(1, Enumerable.Range(0, Calibration.Brake.Length).Select(x => NotchController.BrakeName(NotchController.MapBrake(x))));
        Translate();
        Strings.PropertyChanged += (sender, e) => { Translate(); Show(); };
        bridge.SettingsChanged += Show;
        bridge.StatusUpdated += ShowBusy;
        Loaded += (sender, e) => { Show(); ShowBusy(); };
    }

    public Strings Strings => App.Strings;

    private void Translate()
    {
        loading = true;
        foreach (var choice in choices)
        {
            choice.Value.ItemsSource = Actions.Select(ButtonMapping.Label).ToList();
            AutomationProperties.SetName(choice.Value, Strings.Format("jrets.button.label", ("name", choice.Key)));
        }
        loading = false;
        physicalHeader.Text = Strings.Get("jrets.brake.physical");
        gameHeader.Text = Strings.Get("jrets.brake.game");
    }

    /// <summary>Adds a row of values and returns its empty header.</summary>
    private TextBlock AddRow(int row, IEnumerable<string> values)
    {
        int column = 0;
        TextBlock header = null;
        foreach (string value in values.Prepend(""))
        {
            if (row == 0) BrakeTable.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var text = new TextBlock { Text = value, HorizontalAlignment = HorizontalAlignment.Center };
            if (row == 1 && column > 0) text.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            Grid.SetRow(text, row);
            Grid.SetColumn(text, column++);
            BrakeTable.Children.Add(text);
            header ??= text;
        }
        return header;
    }

    private void Show()
    {
        loading = true;
        foreach (var choice in choices) choice.Value.SelectedIndex = Array.IndexOf(Actions, bridge.Buttons[choice.Key]);
        loading = false;
    }

    private void ShowBusy()
    {
        ButtonGroup.IsEnabled = !bridge.Status.Busy;
        BusyInfo.IsOpen = bridge.Status.Busy;
    }

    private void OnChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        var mapping = new ButtonMapping();
        foreach (var choice in choices) mapping[choice.Key] = Actions[Math.Max(choice.Value.SelectedIndex, 0)];
        bridge.SaveButtons(mapping);
    }
}
