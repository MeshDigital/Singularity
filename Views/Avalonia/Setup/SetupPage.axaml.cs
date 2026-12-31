using Avalonia;
using Avalonia.Controls;
using Singularity.ViewModels.Setup;

namespace Singularity.Views.Avalonia.Setup;

/// <summary>What this PC has and lacks, with an install for each part; looks again while it is on screen.</summary>
public partial class SetupPage : UserControl
{
    public SetupPage() => InitializeComponent();

    public SetupPage(SetupViewModel viewModel) : this() => DataContext = viewModel;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        (DataContext as SetupViewModel)?.Activate();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        (DataContext as SetupViewModel)?.Deactivate();
        base.OnDetachedFromVisualTree(e);
    }
}
