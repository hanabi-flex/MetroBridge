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

    private static readonly Dictionary<string, string> FunctionNames = new()
    {
        [""] = "미할당", ["ADS"] = "교직절환", ["ELBCOS"] = "회생제동차단", ["HLpS"] = "전조등",
        ["HLpDS"] = "전조등 반감", ["TLS"] = "시간표등", ["BzS3"] = "승무원 연락부저", ["PanDS"] = "판타 하강",
        ["PanUS"] = "판타 상승", ["MCBCS"] = "MCB 투입", ["MCBOS"] = "MCB 차단", ["EPanDS"] = "비상 판타 하강",
        ["ACMCS"] = "보조공기압축기", ["PBS"] = "주차제동", ["15KS"] = "15km/h", ["ASOS"] = "특수운전",
        ["Klaxon"] = "경적", ["WWS"] = "창닦이", ["DHS"] = "출입문 반감", ["DOSL"] = "왼쪽 출입문 열림",
        ["DCSL"] = "왼쪽 출입문 닫힘", ["DROSL"] = "왼쪽 출입문 재개폐", ["DoorKeyL"] = "왼쪽 출입문 키",
        ["DOSR"] = "오른쪽 출입문 열림", ["DCSR"] = "오른쪽 출입문 닫힘", ["DROSR"] = "오른쪽 출입문 재개폐",
        ["DoorKeyR"] = "오른쪽 출입문 키", ["DSD"] = "DSD", ["Reverser"] = "역전기"
    };
    private static readonly Choice[] Functions = new[] { "" }.Concat(Protocol.Switches.Keys.OrderBy(x => FunctionNames.GetValueOrDefault(x, x)))
        .Select(x => new Choice(x, x == "" ? FunctionNames[x] : FunctionNames.TryGetValue(x, out string name) && name != x ? name + " (" + x + ")" : x)).ToArray();
    private static readonly Choice[] Modes = [new("Hold", "누르는 동안"), new("Toggle", "토글"), new("Pulse", "단발")];

    private readonly ComboBox function, mode, active, inactive;
    private bool loading;
    public event Action Edited;

    public MappingRow(string button)
    {
        ColumnSpacing = 8;
        foreach (var width in new[] { new GridLength(64), new GridLength(3, GridUnitType.Star), new GridLength(2, GridUnitType.Star), new GridLength(1.5, GridUnitType.Star), new GridLength(1.5, GridUnitType.Star) })
            ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        Children.Add(new TextBlock { Text = button, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 7) });
        function = Add(1, button, "기능", Functions);
        mode = Add(2, button, "동작", Modes);
        active = Add(3, button, "활성 값", null);
        inactive = Add(4, button, "비활성 값", null);
        function.SelectionChanged += (sender, e) => { if (!loading) { ShowValues(null, null); Edited?.Invoke(); } };
        foreach (var box in new[] { mode, active, inactive }) box.SelectionChanged += (sender, e) => { if (!loading) Edited?.Invoke(); };
    }

    public void Show(Mapping mapping)
    {
        loading = true;
        function.SelectedItem = Functions.First(x => x.Value == mapping.Key);
        mode.SelectedItem = Modes.FirstOrDefault(x => x.Value == mapping.Mode) ?? Modes[0];
        loading = false;
        ShowValues(mapping.Active, mapping.Inactive);
    }

    public Mapping Read() => new()
    {
        Key = ((Choice)function.SelectedItem).Value, Mode = ((Choice)mode.SelectedItem).Value,
        Active = (string)active.SelectedItem, Inactive = (string)inactive.SelectedItem
    };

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

    private ComboBox Add(int column, string button, string header, object items)
    {
        var box = new ComboBox { Header = header, ItemsSource = items, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(box, button + " " + header);
        SetColumn(box, column);
        Children.Add(box);
        return box;
    }
}
