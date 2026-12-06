using Coffeehouse.ViewModels;

namespace Coffeehouse.Views;

public partial class VoterProfilePage : ContentPage
{
    private readonly VoterProfileViewModel _viewModel;

    public VoterProfilePage(VoterProfileViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.InitializeAsync();
    }
}
