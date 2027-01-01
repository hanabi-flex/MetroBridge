using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MetroBridge.App.Controls;

/// <summary>A row of equally wide cells showing a handle position or the pressed buttons.</summary>
public sealed partial class NotchStrip : Grid
{
    private NotchCell[] cells = [];

    public NotchStrip() { ColumnSpacing = 4; }

    public void SetLabels(IEnumerable<string> labels)
    {
        Children.Clear();
        ColumnDefinitions.Clear();
        cells = labels.Select(label => new NotchCell { Text = label }).ToArray();
        for (int i = 0; i < cells.Length; i++)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            SetColumn(cells[i], i);
            Children.Add(cells[i]);
        }
    }

    public void ShowPosition(int index, int emergency = -1)
    {
        for (int i = 0; i < cells.Length; i++)
            cells[i].State = i == index ? (i == emergency ? NotchState.Emergency : NotchState.Current) : i < index ? NotchState.Passed : NotchState.Off;
    }

    public void ShowActive(IReadOnlyList<string> active)
    {
        foreach (var cell in cells) cell.State = active.Contains(cell.Text) ? NotchState.Current : NotchState.Off;
    }
}
