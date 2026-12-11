using System.Collections.ObjectModel;
using System.Windows.Input;
using Coffeehouse.Models;
using Coffeehouse.Services;

namespace Coffeehouse.ViewModels;

/// <summary>
/// View model displaying upcoming election and ballot candidate verification notifications
/// with read tracking and one-tap deep navigation.
/// </summary>
public class NotificationsViewModel : ViewModelBase
{
    private readonly INotificationCenterService _notificationCenter;
    private int _unreadCount;

    public ObservableCollection<NotificationItem> Notifications { get; } = new();

    public int UnreadCount
    {
        get => _unreadCount;
        set
        {
            if (_unreadCount != value)
            {
                _unreadCount = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasUnread));
            }
        }
    }

    public bool HasUnread => UnreadCount > 0;
    public bool IsEmpty => !IsBusy && Notifications.Count == 0;

    public ICommand RefreshCommand { get; }
    public ICommand MarkAllReadCommand { get; }
    public ICommand OpenNotificationCommand { get; }

    public NotificationsViewModel(INotificationCenterService notificationCenter)
    {
        _notificationCenter = notificationCenter;
        RefreshCommand = new Command(async () => await LoadAsync());
        MarkAllReadCommand = new Command(async () => await MarkAllReadAsync());
        OpenNotificationCommand = new Command<NotificationItem>(async (item) => await OpenNotificationAsync(item));
    }

    public async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        ErrorMessage = null;
        OnPropertyChanged(nameof(IsEmpty));

        try
        {
            var feed = await _notificationCenter.RefreshAsync(notifyNewOnDevice: false);
            Notifications.Clear();
            foreach (var item in feed.Notifications)
            {
                Notifications.Add(item);
            }
            UnreadCount = feed.UnreadCount;
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not load notifications: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    private async Task MarkAllReadAsync()
    {
        await _notificationCenter.MarkAllAsReadAsync();
        var items = Notifications.ToList();
        Notifications.Clear();
        foreach (var item in items)
        {
            item.IsRead = true;
            Notifications.Add(item);
        }
        UnreadCount = 0;
    }

    private async Task OpenNotificationAsync(NotificationItem? item)
    {
        if (item == null || Shell.Current == null) return;

        if (!item.IsRead)
        {
            await _notificationCenter.MarkAsReadAsync(item.Id);
            item.IsRead = true;
            UnreadCount = _notificationCenter.UnreadCount;
        }

        if (item.Type == "UpcomingElection" && item.ElectionId.HasValue)
        {
            await Shell.Current.GoToAsync($"BallotPage?electionId={item.ElectionId.Value}");
        }
        else if (item.Type == "CandidateVerified" && item.CandidateId.HasValue && item.ContestId.HasValue)
        {
            var encodedName = Uri.EscapeDataString(item.CandidateName ?? string.Empty);
            await Shell.Current.GoToAsync(
                $"CandidateDetailPage?candidateId={item.CandidateId.Value}&contestId={item.ContestId.Value}&name={encodedName}");
        }
        else if (item.CandidateProfileId.HasValue)
        {
            await Shell.Current.GoToAsync($"CandidateProfileDetailPage?id={item.CandidateProfileId.Value}");
        }
    }
}
