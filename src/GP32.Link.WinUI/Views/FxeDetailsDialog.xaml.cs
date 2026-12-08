using GP32.Link.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GP32.Link.WinUI.Views;

public sealed partial class FxeDetailsDialog : ContentDialog
{
    private readonly FxeDetailsViewModel _viewModel;

    public FxeDetailsDialog(FxeDetailsViewModel viewModel, XamlRoot xamlRoot)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        XamlRoot = xamlRoot;
    }

    // The dialog stays open after a save so the new values and the result stay visible.
    private async void Save_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        var deferral = args.GetDeferral();
        try
        {
            await _viewModel.SaveAsync();
        }
        finally
        {
            deferral.Complete();
        }
    }
}
