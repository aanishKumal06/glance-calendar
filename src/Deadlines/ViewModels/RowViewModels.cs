using System.Windows.Input;
using System.Windows.Media;
using Deadlines.Models;
using Deadlines.Services;

namespace Deadlines.ViewModels;

public sealed class DeadlineRow
{
    public required Deadline Item { get; init; }
    public required string DateLabel { get; init; }
    public required string RelativeLabel { get; init; }
    public required Urgency Urgency { get; init; }
    public required Brush Dot { get; init; }
    public required ICommand Open { get; init; }
    public required ICommand Done { get; init; }
    public string Title => Item.Title;
    public bool IsTask => Item.Kind == ItemKind.Task;
}

public sealed class DeadlineGroup
{
    public required string Title { get; init; }
    public required bool IsOverdue { get; init; }
    public required IReadOnlyList<DeadlineRow> Rows { get; init; }
}

/// <summary>A checkbox in Settings for one calendar or task list.</summary>
public sealed class SourceToggle : ObservableObject
{
    private readonly Action<SourceToggle> _changed;
    private bool _isSelected;

    public SourceToggle(string id, string name, string colorHex, bool selected, Action<SourceToggle> changed)
    {
        Id = id;
        Name = name;
        _isSelected = selected;
        _changed = changed;
        Dot = BrushCache.FromHex(colorHex);
    }

    public string Id { get; }
    public string Name { get; }
    public Brush Dot { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set { if (Set(ref _isSelected, value)) _changed(this); }
    }
}

internal static class BrushCache
{
    private static readonly Dictionary<string, Brush> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static Brush FromHex(string hex)
    {
        if (Cache.TryGetValue(hex, out var b)) return b;
        try
        {
            b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        }
        catch
        {
            b = new SolidColorBrush(Colors.Gray);
        }
        b.Freeze();
        Cache[hex] = b;
        return b;
    }
}
