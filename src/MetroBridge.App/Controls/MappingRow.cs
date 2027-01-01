using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace MetroBridge.App.Controls;

/// <summary>Chooses what one physical button sends to Hmmsim Metro.</summary>
public sealed partial class MappingRow : Grid
{
    private sealed record Choice(string Value, string Label) { public override string ToString() => Label; }

    // These functions are shown as they are written in the protocol.
    private static readonly Dictionary<string, string> Untranslated = new() { ["DSD"] = "DSD", ["15KS"] = "15km/h" };
    private static Strings Strings => App.Strings;

    private readonly string button;
    private readonly ComboBox function, mode, active, inactive;
    private bool loading;
    public event Action Edited;

    public MappingRow(string button)
    {
        this.button = button;
        ColumnSpacing = 8;
        foreach (var width in new[] { new GridLength(64), new GridLength(3, GridUnitType.Star), new GridLength(2, GridUnitType.Star), new GridLength(1.5, GridUnitType.Star), new GridLength(1.5, GridUnitType.Star) })
            ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        Children.Add(new TextBlock { Text = button, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 7) });
        function = Add(1);
        mode = Add(2);
        active = Add(3);
        inactive = Add(4);
        ShowTexts(new Mapping());
        function.SelectionChanged += (sender, e) => { if (!loading) { ShowValues(null, null); Edited?.Invoke(); } };
        foreach (var box in new[] { mode, active, inactive }) box.SelectionChanged += (sender, e) => { if (!loading) Edited?.Invoke(); };
    }

    /// <summary>Shows the row in the language chosen now and keeps what is selected.</summary>
    public void Translate() => ShowTexts(Read());

    public void Show(Mapping mapping)
    {
        loading = true;
        function.SelectedItem = ((Choice[])function.ItemsSource).First(x => x.Value == mapping.Key);
        var modes = (Choice[])mode.ItemsSource;
        mode.SelectedItem = modes.FirstOrDefault(x => x.Value == mapping.Mode) ?? modes[0];
        loading = false;
        ShowValues(mapping.Active, mapping.Inactive);
    }

    public Mapping Read() => new()
    {
        Key = ((Choice)function.SelectedItem).Value, Mode = ((Choice)mode.SelectedItem).Value,
        Active = (string)active.SelectedItem, Inactive = (string)inactive.SelectedItem
    };

    private void ShowTexts(Mapping mapping)
    {
        loading = true;
        foreach (var (box, name) in new[] { (function, "function"), (mode, "mode"), (active, "active"), (inactive, "inactive") })
        {
            string header = Strings.Get("mapping." + name);
            box.Header = header;
            AutomationProperties.SetName(box, button + " " + header);
        }
        function.ItemsSource = Protocol.Switches.Keys
            .Select(key => new Choice(key, Untranslated.GetValueOrDefault(key) ?? Strings.Get("mapping.key." + key)))
            .OrderBy(x => x.Label)
            .Select(x => x.Label == x.Value ? x : x with { Label = x.Label + " (" + x.Value + ")" })
            .Prepend(new Choice("", Strings.Get("mapping.key.none"))).ToArray();
        mode.ItemsSource = new[] { "Hold", "Toggle", "Pulse" }.Select(x => new Choice(x, Strings.Get("mapping.mode." + x.ToLowerInvariant()))).ToArray();
        Show(mapping);
    }

    private void ShowValues(string on, string off)
    {
        string key = ((Choice)function.SelectedItem).Value;
        string[] values = key == "" ? ["On", "Off"] : Protocol.Switches[key];
        if (!values.Contains(on)) on = key == "WWS" ? "1" : values[0];
        if (!values.Contains(off) || off == on) off = values.Contains("Off") && on != "Off" ? "Off" : values.First(x => x != on);
        loading = true;
        active.ItemsSource = values;
        inactive.ItemsSource = values;
        active.SelectedItem = on;
        inactive.SelectedItem = off;
        mode.IsEnabled = active.IsEnabled = inactive.IsEnabled = key != "";
        loading = false;
    }

    private ComboBox Add(int column)
    {
        var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        SetColumn(box, column);
        Children.Add(box);
        return box;
    }
}
