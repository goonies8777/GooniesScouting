using CommunityToolkit.Mvvm.ComponentModel;

namespace GooniesScouting.Core.ViewModels;

/// <summary>
/// Shared responsive breakpoint state driven by MainView's live viewport width.
/// Screens narrower than <see cref="CompactBreakpoint"/> (phones in portrait / narrow desktop windows)
/// switch to compact mobile layouts while tablets and desktop keep the full multi-column layout.
/// </summary>
public sealed partial class ResponsiveLayoutState : ObservableObject
{
    public const double CompactBreakpoint = 600.0;

    [ObservableProperty]
    private bool _isCompact;

    public bool IsWide => !IsCompact;

    public void UpdateViewportWidth(double width)
    {
        if (width <= 0 || double.IsNaN(width) || double.IsInfinity(width))
        {
            return;
        }

        IsCompact = width < CompactBreakpoint;
    }

    partial void OnIsCompactChanged(bool value)
    {
        OnPropertyChanged(nameof(IsWide));
    }
}
