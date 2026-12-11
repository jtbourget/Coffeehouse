using Coffeehouse.Models;
using Coffeehouse.ViewModels;

namespace Coffeehouse.Views;

public partial class CandidateProfilesListPage : ContentPage
{
    private readonly CandidateProfilesListViewModel _viewModel;

    public CandidateProfilesListPage(CandidateProfilesListViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.RefreshStateAsync();
    }

    private void OnProfileCardTapped(object? sender, TappedEventArgs e)
    {
        if (sender is BindableObject element && element.BindingContext is CandidateProfileDisplay profile)
        {
            _viewModel.SelectProfileCommand.Execute(profile);
        }
    }
}
