using Coffeehouse.Models;
using Coffeehouse.ViewModels;

namespace Coffeehouse.Views;

public partial class CandidateProfileDetailPage : ContentPage
{
    private readonly CandidateProfileDetailViewModel _viewModel;

    public CandidateProfileDetailPage(CandidateProfileDetailViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.RefreshAsync();
    }

    private void OnVideoTileTapped(object? sender, TappedEventArgs e)
    {
        if (sender is BindableObject element && element.BindingContext is Video video)
        {
            _viewModel.PlayVideoCommand.Execute(video);
        }
    }
}
