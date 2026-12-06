using Coffeehouse.ViewModels;

namespace Coffeehouse.Views;

public partial class VideoPlayerPage : ContentPage, IQueryAttributable
{
    private readonly VideoPlayerViewModel _viewModel;

    public VideoPlayerPage(VideoPlayerViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
        VideoWebView.HandlerChanged += OnWebViewHandlerChanged;
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        _viewModel.ApplyQueryAttributes(query);
    }

    private void OnWebViewHandlerChanged(object? sender, EventArgs e)
    {
#if ANDROID
        if (VideoWebView.Handler?.PlatformView is Android.Webkit.WebView androidWebView)
        {
            androidWebView.Settings.JavaScriptEnabled = true;
            androidWebView.Settings.MediaPlaybackRequiresUserGesture = false;
            androidWebView.Settings.DomStorageEnabled = true;
            androidWebView.Settings.AllowFileAccess = true;
            androidWebView.Settings.MixedContentMode = Android.Webkit.MixedContentHandling.AlwaysAllow;
            androidWebView.SetWebChromeClient(new Android.Webkit.WebChromeClient());
        }
#endif
    }
}
