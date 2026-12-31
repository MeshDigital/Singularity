using Avalonia;
using Avalonia.Controls;
using Singularity.ViewModels.Karaoke.Dance;

namespace Singularity.Views.Avalonia.Karaoke.Dance;

/// <summary>The Kinect check; stops the Kinect when the page is left.</summary>
public partial class KinectPanel : UserControl
{
    public KinectPanel()
    {
        InitializeComponent();
        View.PersonClicked += person => (DataContext as KinectSetupViewModel)?.Toggle(person);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        (DataContext as KinectSetupViewModel)?.Stop();
        base.OnDetachedFromVisualTree(e);
    }
}
