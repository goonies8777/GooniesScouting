using Avalonia;
using Avalonia.Controls;
using GooniesScouting.Core.ViewModels;

namespace GooniesScouting.Core.Views;

public partial class MainView : UserControl
{
    public MainView()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateResponsiveLayout(Bounds.Width);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        UpdateResponsiveLayout(Bounds.Width);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateResponsiveLayout(e.NewSize.Width);
    }

    private void UpdateResponsiveLayout(double width)
    {
        if (width <= 0 || double.IsNaN(width) || double.IsInfinity(width))
        {
            return;
        }

        var isCompact = width < ResponsiveLayoutState.CompactBreakpoint;
        Classes.Set("compact", isCompact);

        if (DataContext is MainViewModel vm)
        {
            vm.Layout.UpdateViewportWidth(width);
        }
    }
}
