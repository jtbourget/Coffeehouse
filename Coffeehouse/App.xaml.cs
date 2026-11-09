using Coffeehouse.Views;

namespace Coffeehouse
{
    /// <summary>
    /// Application entry point. Sets up the main navigation structure.
    /// Uses NavigationPage with AddressPage as the starting page,
    /// matching the todolist sample's navigation pattern.
    /// </summary>
    public partial class App : Application
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="App"/> class.
        /// </summary>
        public App()
        {
            // Initialize the user interface components.
            InitializeComponent();
        }

        /// <summary>
        /// Creates the main application window using AppShell for tabbed navigation.
        /// </summary>
        protected override Window CreateWindow(IActivationState? activationState)
        {
            var window = new Window(new AppShell());
#if WINDOWS
            window.Created += (s, e) =>
            {
                try
                {
                    var platformView = window.Handler?.PlatformView;
                    if (platformView != null)
                    {
                        var handle = WinRT.Interop.WindowNative.GetWindowHandle(platformView);
                        var id = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(handle);
                        var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(id);
                        var iconPath = System.IO.Path.Combine(System.AppContext.BaseDirectory, "Resources", "AppIcon", "appicon.ico");
                        if (System.IO.File.Exists(iconPath))
                        {
                            appWindow.SetIcon(iconPath);
                        }
                        else
                        {
                            var fallbackPath = System.IO.Path.Combine(System.AppContext.BaseDirectory, "appicon.ico");
                            if (System.IO.File.Exists(fallbackPath))
                            {
                                appWindow.SetIcon(fallbackPath);
                            }
                        }
                    }
                }
                catch
                {
                    // Ignore and let default window icon display
                }
            };
#endif
            return window;
        }
    }
}