using System.Net;
using System.Windows.Input;
using Coffeehouse.Services;

namespace Coffeehouse.ViewModels;

[QueryProperty(nameof(VideoTitle), "title")]
[QueryProperty(nameof(VideoUrl), "url")]
public class VideoPlayerViewModel : ViewModelBase
{
    private string _videoTitle = "Campaign Video";
    private string _videoUrl = string.Empty;
    private HtmlWebViewSource _playerSource = new();

    public string VideoTitle
    {
        get => _videoTitle;
        set
        {
            var decoded = Uri.UnescapeDataString(value ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(decoded))
            {
                _videoTitle = decoded;
                OnPropertyChanged();
            }
        }
    }

    public string VideoUrl
    {
        get => _videoUrl;
        set
        {
            var decoded = Uri.UnescapeDataString(value ?? string.Empty);
            _videoUrl = ApiSettings.ResolveUrl(decoded);
            OnPropertyChanged();
            UpdatePlayerSource();
        }
    }

    public HtmlWebViewSource PlayerSource
    {
        get => _playerSource;
        set { _playerSource = value; OnPropertyChanged(); }
    }

    public ICommand OpenInBrowserCommand { get; }

    public VideoPlayerViewModel()
    {
        OpenInBrowserCommand = new Command(async () => await OpenInBrowserAsync());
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
                Html = $$"""
                <!DOCTYPE html>
                <html>
                <head>
                    <meta name="viewport" content="width=device-width, initial-scale=1.0" />
                    <style>
                        body { margin: 0; background: #111; display: flex; flex-direction: column; justify-content: center; align-items: center; height: 100vh; font-family: sans-serif; color: #fff; }
                        video { width: 100%; max-height: 85vh; background: #000; }
                    </style>
                </head>
                <body>
                    <video controls autoplay playsinline preload="metadata" aria-label="{{encodedTitle}}">
                        <source src="{{encodedUrl}}" type="video/mp4" />
                        Your device cannot play this video inline. Use Open in Browser below.
                    </video>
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
                        body { margin: 0; padding: 24px; background: #1a1a1a; color: #eee; font-family: sans-serif; display: flex; flex-direction: column; justify-content: center; align-items: center; height: 100vh; box-sizing: border-box; text-align: center; }
                        a { color: #E8DCCA; word-break: break-all; }
                    </style>
                </head>
                <body>
                    <h3>{{encodedTitle}}</h3>
                    <p>External campaign video link:</p>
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
