using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Singularity.ViewModels.Karaoke;

namespace Singularity.Views.Avalonia.Karaoke;

public partial class SongSelectPage : UserControl
{
    public SongSelectPage()
    {
        InitializeComponent();
        SongList.DoubleTapped += (_, _) => SingSelected();
        SongList.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) SingSelected();
            // At the edge of the wall the list leaves an arrow key alone, and the window would seek the player with it.
            else if (e.Key is not (Key.Left or Key.Right)) return;
            e.Handled = true;
        };
        SearchBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) SearchBox.Text = "";
            else if (e.Key is Key.Enter or Key.Down) FocusWall();
            else return;
            e.Handled = true;
        };
        // Before the list sees it: Ctrl+Left and Ctrl+Right choose the version, plain arrows move around the wall.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.Control || e.Key is not (Key.Left or Key.Right) || e.Source is TextBox) return;
            if (DataContext is SongSelectViewModel vm) vm.StepVersion(vm.Browse.Current, e.Key == Key.Right ? +1 : -1);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }

    /// <summary>Typing anywhere on the page searches.</summary>
    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Handled || e.Source is TextBox || string.IsNullOrWhiteSpace(e.Text)) return;
        SearchBox.Text += e.Text;
        SearchBox.CaretIndex = SearchBox.Text?.Length ?? 0;
        SearchBox.Focus();
        e.Handled = true;
    }

    /// <summary>To the highlighted song, or the first.</summary>
    private void FocusWall()
    {
        if (SongList.ItemCount == 0) return;
        if (SongList.SelectedIndex < 0) SongList.SelectedIndex = 0;
        SongList.ScrollIntoView(SongList.SelectedIndex);
        SongList.ContainerFromIndex(SongList.SelectedIndex)?.Focus(NavigationMethod.Directional);
    }

    public SongSelectPage(SongSelectViewModel viewModel) : this()
    {
        DataContext = viewModel;
    }

    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (DataContext is not SongSelectViewModel vm) return;
        vm.RefreshScreens();
        await vm.EnsureLoadedAsync();
        if (SongList.SelectedIndex >= 0) FocusWall(); // back from a song: carry on where it was picked
        vm.ShowOnStage();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        (DataContext as SongSelectViewModel)?.StopPreview();
        base.OnDetachedFromVisualTree(e);
    }

    private void SingSelected()
    {
        if (DataContext is SongSelectViewModel vm && SongList.SelectedItem is SongCardViewModel card && vm.SingCommand.CanExecute(card))
            vm.SingCommand.Execute(card);
    }
}
