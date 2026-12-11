using Coffeehouse.Models;
using Coffeehouse.ViewModels;

namespace Coffeehouse.Views;

public partial class CandidateDetailPage : ContentPage
{
    public CandidateDetailPage(CandidateDetailViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        if (BindingContext is CandidateDetailViewModel viewModel)
        {
            await viewModel.LoadCandidateAsync(viewModel.CandidateId, viewModel.ContestId, viewModel.CandidateName);
        }
    }

    private void OnVideoTileTapped(object? sender, TappedEventArgs e)
    {
        if (sender is BindableObject element
            && element.BindingContext is Video video
            && BindingContext is CandidateDetailViewModel viewModel)
        {
            viewModel.PlayVideoCommand.Execute(video);
        }
    }
}
