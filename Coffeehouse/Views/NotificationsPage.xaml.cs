using Coffeehouse.Models;
using Coffeehouse.ViewModels;

namespace Coffeehouse.Views;

public partial class NotificationsPage : ContentPage
{
    private readonly NotificationsViewModel _viewModel;

    public NotificationsPage(NotificationsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.LoadAsync();
    }

    private void OnNotificationTapped(object? sender, TappedEventArgs e)
    {
        if (sender is BindableObject element && element.BindingContext is NotificationItem item)
        {
            _viewModel.OpenNotificationCommand.Execute(item);
        }
    }
}
