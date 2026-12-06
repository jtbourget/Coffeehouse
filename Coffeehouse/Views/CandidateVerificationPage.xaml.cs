using Coffeehouse.ViewModels;

namespace Coffeehouse.Views;

public partial class CandidateVerificationPage : ContentPage
{
    public CandidateVerificationPage(CandidateVerificationViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
