using Avalonia.Controls;

namespace Singularity.Views.Avalonia.Karaoke;

public partial class SingStageView : UserControl
{
    public SingStageView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Dance.Width = e.NewSize.Width * Karaoke.Dance.DancePanel.WidthShare;
    }
}
