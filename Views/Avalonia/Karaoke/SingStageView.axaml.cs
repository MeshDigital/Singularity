using Avalonia.Controls;

namespace Singularity.Views.Avalonia.Karaoke;

public partial class SingStageView : UserControl
{
    public SingStageView()
    {
        InitializeComponent();
        Dance.Stage = Stage;
    }
}
