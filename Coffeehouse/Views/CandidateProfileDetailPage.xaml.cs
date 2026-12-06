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
}
