using System.Net;
using System.Windows.Input;
using Coffeehouse.Models;
using Coffeehouse.Services;

namespace Coffeehouse.ViewModels;

/// <summary>
/// View model powering the full-screen TikTok-style campaign video player and playlist navigation.
/// </summary>
public class VideoPlayerViewModel : ViewModelBase, IQueryAttributable
{
    private string _videoTitle = "Campaign Video";
    private string _videoUrl = string.Empty;
    private string _candidateName = "Candidate";
    private string? _photoUrl;
    private bool _isVerified;
    private string _uploadedDateText = string.Empty;
    private bool _isLiked;
    private int _likeCount = 1;
    private List<Video> _playlist = new();
    private int _currentIndex;
    private HtmlWebViewSource _playerSource = new();

    public string VideoTitle
    {
        get => _videoTitle;
        set { if (_videoTitle != value) { _videoTitle = value; OnPropertyChanged(); } }
    }

    public string VideoUrl
    {
        get => _videoUrl;
        set
        {
            _videoUrl = ApiSettings.ResolveUrl(value);
            OnPropertyChanged();
            UpdatePlayerSource();
        }
    }

    public string CandidateName
    {
        get => _candidateName;
        set
        {
            if (_candidateName != value)
            {
                _candidateName = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CandidateHandle));
            }
        }
    }

    public string CandidateHandle
    {
        get
        {
            var compact = new string((CandidateName ?? "candidate")
                .Where(char.IsLetterOrDigit)
                .ToArray())
                .ToLowerInvariant();
            return string.IsNullOrEmpty(compact) ? "@candidate" : $"@{compact}";
        }
    }

    public string? PhotoUrl
    {
        get => _photoUrl;
        set { if (_photoUrl != value) { _photoUrl = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasPhoto)); } }
    }

    public bool HasPhoto => !string.IsNullOrWhiteSpace(PhotoUrl);

    public bool IsVerified
    {
        get => _isVerified;
        set { if (_isVerified != value) { _isVerified = value; OnPropertyChanged(); } }
    }

    public string UploadedDateText
    {
        get => _uploadedDateText;
        set { if (_uploadedDateText != value) { _uploadedDateText = value; OnPropertyChanged(); } }
    }

    public bool IsLiked
    {
        get => _isLiked;
        set
        {
            if (_isLiked != value)
            {
                _isLiked = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HeartIcon));
            }
        }
    }

    public int LikeCount
    {
        get => _likeCount;
        set { if (_likeCount != value) { _likeCount = value; OnPropertyChanged(); } }
    }

    public string HeartIcon => IsLiked ? "♥" : "♡";

    public bool HasMultipleVideos => _playlist.Count > 1;
    public bool CanGoPrevious => _currentIndex > 0;
    public bool CanGoNext => _currentIndex < _playlist.Count - 1;
    public string CounterText => _playlist.Count > 1 ? $"{_currentIndex + 1} / {_playlist.Count}" : string.Empty;

    public HtmlWebViewSource PlayerSource
    {
        get => _playerSource;
        set { _playerSource = value; OnPropertyChanged(); }
    }

    public ICommand OpenInBrowserCommand { get; }
    public ICommand CloseCommand { get; }
    public ICommand ToggleLikeCommand { get; }
    public ICommand PreviousVideoCommand { get; }
    public ICommand NextVideoCommand { get; }

    public VideoPlayerViewModel()
    {
        OpenInBrowserCommand = new Command(async () => await OpenInBrowserAsync());
        CloseCommand = new Command(async () =>
        {
            if (Shell.Current != null)
            {
                await Shell.Current.GoToAsync("..");
            }
        });
        ToggleLikeCommand = new Command(() =>
        {
            IsLiked = !IsLiked;
            LikeCount += IsLiked ? 1 : -1;
        });
        PreviousVideoCommand = new Command(() => MoveToIndex(_currentIndex - 1));
        NextVideoCommand = new Command(() => MoveToIndex(_currentIndex + 1));
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("candidateName", out var nameObj) && nameObj is string name && !string.IsNullOrWhiteSpace(name))
        {
            CandidateName = name;
        }
        if (query.TryGetValue("isVerified", out var verObj) && verObj is bool verified)
        {
            IsVerified = verified;
        }
        if (query.TryGetValue("photoUrl", out var photoObj) && photoObj is string photo)
        {
            PhotoUrl = string.IsNullOrWhiteSpace(photo) ? null : photo;
        }

        if (query.TryGetValue("playlist", out var listObj) && listObj is List<Video> videos && videos.Count > 0)
        {
            _playlist = videos;
            var startIdx = 0;
            if (query.TryGetValue("index", out var idxObj) && idxObj is int idx && idx >= 0 && idx < videos.Count)
            {
                startIdx = idx;
            }
            MoveToIndex(startIdx);
            return;
        }

        var title = query.TryGetValue("title", out var tObj) ? tObj?.ToString() : null;
        var url = query.TryGetValue("url", out var uObj) ? uObj?.ToString() : null;
        if (!string.IsNullOrWhiteSpace(title))
        {
            VideoTitle = Uri.UnescapeDataString(title);
        }
        if (!string.IsNullOrWhiteSpace(url))
        {
            VideoUrl = Uri.UnescapeDataString(url);
        }
    }

    private void MoveToIndex(int index)
    {
        if (index < 0 || index >= _playlist.Count) return;
        _currentIndex = index;
        var current = _playlist[index];

        VideoTitle = string.IsNullOrWhiteSpace(current.Title) ? "Campaign Video" : current.Title;
        UploadedDateText = current.UploadedAt == default
            ? "Original Campaign Audio"
            : $"Original Campaign Audio · {current.UploadedAt:MMM dd, yyyy}";
        IsLiked = false;
        LikeCount = 1 + (current.Id % 9);
        VideoUrl = current.VideoUrl;

        OnPropertyChanged(nameof(HasMultipleVideos));
        OnPropertyChanged(nameof(CanGoPrevious));
        OnPropertyChanged(nameof(CanGoNext));
        OnPropertyChanged(nameof(CounterText));
    }

    private void UpdatePlayerSource()
    {
        if (string.IsNullOrWhiteSpace(VideoUrl)) return;

        var encodedUrl = WebUtility.HtmlEncode(VideoUrl);
        var encodedTitle = WebUtility.HtmlEncode(VideoTitle);
        var isDirectVideo = VideoUrl.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)
            || VideoUrl.EndsWith(".mov", StringComparison.OrdinalIgnoreCase)
            || VideoUrl.EndsWith(".webm", StringComparison.OrdinalIgnoreCase)
            || VideoUrl.EndsWith(".m4v", StringComparison.OrdinalIgnoreCase)
            || VideoUrl.Contains("/videos/", StringComparison.OrdinalIgnoreCase);

        if (isDirectVideo)
        {
            PlayerSource = new HtmlWebViewSource
            {
                BaseUrl = ApiSettings.BaseAddress,
                Html = $$"""
                <!DOCTYPE html>
                <html>
                <head>
                    <meta name="viewport" content="width=device-width, initial-scale=1.0, maximum-scale=1.0, user-scalable=no" />
                    <style>
                        html, body { margin: 0; padding: 0; width: 100%; height: 100%; background: #000; overflow: hidden; font-family: sans-serif; }
                        .stage { position: relative; width: 100%; height: 100%; display: flex; align-items: center; justify-content: center; background: #000; }
                        video { width: 100%; height: 100%; object-fit: cover; background: #000; }
                        .status { position: absolute; top: 76px; left: 50%; transform: translateX(-50%); background: rgba(0,0,0,0.65); color: #fff; padding: 8px 14px; border-radius: 18px; font-size: 13px; display: none; z-index: 10; }
                    </style>
                </head>
                <body>
                    <div class="stage">
                        <video id="vid" src="{{encodedUrl}}" controls autoplay loop playsinline webkit-playsinline preload="auto" aria-label="{{encodedTitle}}"></video>
                        <div id="status" class="status"></div>
                    </div>
                    <script>
                        (function() {
                            var v = document.getElementById('vid');
                            var s = document.getElementById('status');
                            function showStatus(msg) {
                                s.textContent = msg;
                                s.style.display = 'block';
                            }
                            v.addEventListener('error', function() {
                                showStatus('Could not load video. Check API is running or tap Open.');
                            });
                            v.addEventListener('playing', function() {
                                if (v.muted) {
                                    showStatus('Tap video to unmute');
                                } else {
                                    s.style.display = 'none';
                                }
                            });
                            v.addEventListener('click', function() {
                                if (v.muted) {
                                    v.muted = false;
                                    v.play().catch(function(){});
                                    s.style.display = 'none';
                                } else if (v.paused) {
                                    v.play().catch(function(){});
                                } else {
                                    v.pause();
                                }
                            });
                            var p = v.play();
                            if (p && p.catch) {
                                p.catch(function() {
                                    v.muted = true;
                                    v.play().catch(function() {
                                        showStatus('Tap ▶ to play video');
                                    });
                                });
                            }
                        })();
                    </script>
                </body>
                </html>
                """
            };
        }
        else
        {
            PlayerSource = new HtmlWebViewSource
            {
                Html = $$"""
                <!DOCTYPE html>
                <html>
                <head>
                    <meta name="viewport" content="width=device-width, initial-scale=1.0" />
                    <style>
                        body { margin: 0; padding: 32px; background: linear-gradient(160deg, #16120E 0%, #000000 100%); color: #fff; font-family: sans-serif; display: flex; flex-direction: column; justify-content: center; align-items: center; height: 100vh; box-sizing: border-box; text-align: center; }
                        .badge { background: rgba(170,130,78,0.25); color: #E8DCCA; padding: 6px 14px; border-radius: 20px; font-size: 12px; margin-bottom: 12px; }
                        a { color: #E8DCCA; word-break: break-all; }
                    </style>
                </head>
                <body>
                    <div class="badge">External Campaign Video</div>
                    <h2>{{encodedTitle}}</h2>
                    <p><a href="{{encodedUrl}}">{{encodedUrl}}</a></p>
                </body>
                </html>
                """
            };
        }
    }

    private async Task OpenInBrowserAsync()
    {
        if (string.IsNullOrWhiteSpace(VideoUrl)) return;
        try
        {
            await Launcher.Default.OpenAsync(new Uri(VideoUrl));
        }
        catch
        {
            ErrorMessage = "Could not open video URL.";
        }
    }
}
