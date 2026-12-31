using Avalonia;
using Avalonia.Controls;
using Singularity.ViewModels.Karaoke.Dance;

namespace Singularity.Views.Avalonia.Karaoke.Dance;

public partial class DancersButton : UserControl
{
    public DancersButton()
    {
        InitializeComponent();
        if (Open.Flyout is { } flyout)
        {
            flyout.Opened += (_, _) => (DataContext as DancersViewModel)?.Opened();
            flyout.Closed += (_, _) => (DataContext as DancersViewModel)?.Closed();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        (DataContext as DancersViewModel)?.Refresh();
    }
}
