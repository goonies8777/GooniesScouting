using GooniesScouting.Core.ViewModels;
using Xunit;

namespace GooniesScouting.Tests;

public sealed class ResponsiveLayoutTests
{
    [Fact]
    public void UpdateViewportWidth_SwitchesBetweenCompactAndWideAtBreakpoint()
    {
        var layout = new ResponsiveLayoutState();
        var changedProps = new List<string>();
        layout.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not null)
            {
                changedProps.Add(e.PropertyName);
            }
        };

        Assert.False(layout.IsCompact);
        Assert.True(layout.IsWide);

        // Phone portrait width (~390dp) -> compact
        layout.UpdateViewportWidth(390);
        Assert.True(layout.IsCompact);
        Assert.False(layout.IsWide);
        Assert.Contains(nameof(ResponsiveLayoutState.IsCompact), changedProps);
        Assert.Contains(nameof(ResponsiveLayoutState.IsWide), changedProps);

        // Ignore invalid/zero widths
        layout.UpdateViewportWidth(0);
        layout.UpdateViewportWidth(double.NaN);
        Assert.True(layout.IsCompact);

        // Tablet / desktop width (>= 600dp) -> wide
        changedProps.Clear();
        layout.UpdateViewportWidth(ResponsiveLayoutState.CompactBreakpoint);
        Assert.False(layout.IsCompact);
        Assert.True(layout.IsWide);
        Assert.Contains(nameof(ResponsiveLayoutState.IsCompact), changedProps);
        Assert.Contains(nameof(ResponsiveLayoutState.IsWide), changedProps);
    }
}
