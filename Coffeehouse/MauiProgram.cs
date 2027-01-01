using Coffeehouse.Services;
using Coffeehouse.ViewModels;
using Coffeehouse.Views;
using Microsoft.Extensions.Logging;

namespace Coffeehouse
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                    fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                });

            RemoveNativeFieldChrome();

#if DEBUG
            builder.Logging.AddDebug();
            builder.Logging.AddConsole();
            builder.Logging.SetMinimumLevel(LogLevel.Debug);
#else
            builder.Logging.AddConsole();
            builder.Logging.SetMinimumLevel(LogLevel.Information);
#endif

            // --- Authentication & Token Storage Services ---
            builder.Services.AddSingleton<ITokenStore, SecureTokenStore>();
            builder.Services.AddTransient<AuthTokenHandler>();
            builder.Services.AddSingleton<IDeviceAddressStore, SecureDeviceAddressStore>();
            builder.Services.AddTransient<DeviceAddressHandler>();

            // --- HTTP Client Registrations ---
            var baseUri = new Uri(ApiSettings.BaseAddress);

            // Auth client (without AuthTokenHandler)
            var authHttpBuilder = builder.Services.AddHttpClient<IAuthService, AuthService>(client =>
            {
                client.BaseAddress = baseUri;
                client.Timeout = ApiSettings.RequestTimeout;
            });

            // Candidate profile client (with AuthTokenHandler)
            var candidateHttpBuilder = builder.Services.AddHttpClient<ICandidateProfileApiClient, CandidateProfileApiClient>(client =>
            {
                client.BaseAddress = baseUri;
                client.Timeout = ApiSettings.UploadTimeout;
            }).AddHttpMessageHandler<AuthTokenHandler>();

            // Legacy CoffeehouseApi client for ballot and address features
            var legacyHttpBuilder = builder.Services.AddHttpClient("CoffeehouseApi", client =>
            {
                client.BaseAddress = baseUri;
                client.Timeout = ApiSettings.RequestTimeout;
            }).AddHttpMessageHandler<AuthTokenHandler>().AddHttpMessageHandler<DeviceAddressHandler>();

#if DEBUG
            authHttpBuilder.ConfigurePrimaryHttpMessageHandler(() => new DevCertificateHandler());
            candidateHttpBuilder.ConfigurePrimaryHttpMessageHandler(() => new DevCertificateHandler());
            legacyHttpBuilder.ConfigurePrimaryHttpMessageHandler(() => new DevCertificateHandler());
#endif

            builder.Services.AddSingleton<IApiService, ApiService>();
            builder.Services.AddSingleton<ILocalNotificationService, LocalNotificationService>();
            builder.Services.AddSingleton<INotificationCenterService, NotificationCenterService>();

            // --- ViewModels ---
            builder.Services.AddTransient<AddressViewModel>();
            builder.Services.AddTransient<BallotViewModel>();
            builder.Services.AddTransient<CandidateDetailViewModel>();
            builder.Services.AddTransient<ElectionsViewModel>();
            builder.Services.AddTransient<VotingListViewModel>();

            // Candidate profile management ViewModels
            builder.Services.AddTransient<LoginViewModel>();
            builder.Services.AddTransient<CandidateProfilesListViewModel>();
            builder.Services.AddTransient<CandidateProfileDetailViewModel>();
            builder.Services.AddTransient<CandidateProfileEditViewModel>();
            builder.Services.AddTransient<CandidateVerificationViewModel>();
            builder.Services.AddTransient<VideoPlayerViewModel>();
            builder.Services.AddTransient<VoterProfileViewModel>();
            builder.Services.AddTransient<NotificationsViewModel>();

            // --- Pages ---
            builder.Services.AddTransient<MainPage>();
            builder.Services.AddTransient<AddressPage>();
            builder.Services.AddTransient<BallotPage>();
            builder.Services.AddTransient<CandidateDetailPage>();
            builder.Services.AddTransient<ElectionsPage>();
            builder.Services.AddTransient<VotingListPage>();
            builder.Services.AddTransient<VotingListDetailsPage>();

            // Candidate profile management Pages
            builder.Services.AddTransient<LoginPage>();
            builder.Services.AddTransient<CandidateProfilesListPage>();
            builder.Services.AddTransient<CandidateProfileDetailPage>();
            builder.Services.AddTransient<CandidateProfileEditPage>();
            builder.Services.AddTransient<CandidateVerificationPage>();
            builder.Services.AddTransient<VideoPlayerPage>();
            builder.Services.AddTransient<VoterProfilePage>();
            builder.Services.AddTransient<NotificationsPage>();

            return builder.Build();
        }

        /// <summary>
        /// Text fields sit inside rounded InputField borders (see Styles.xaml), so the platform's own
        /// underline or box around Entry and Editor is removed to avoid drawing two outlines.
        /// </summary>
        private static void RemoveNativeFieldChrome()
        {
            Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("NoChrome", (handler, view) =>
            {
#if ANDROID
                handler.PlatformView.BackgroundTintList =
                    Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);
#elif WINDOWS
                handler.PlatformView.BorderThickness = new Microsoft.UI.Xaml.Thickness(0);
#elif IOS || MACCATALYST
                handler.PlatformView.BorderStyle = UIKit.UITextBorderStyle.None;
#endif
            });

            Microsoft.Maui.Handlers.EditorHandler.Mapper.AppendToMapping("NoChrome", (handler, view) =>
            {
#if ANDROID
                handler.PlatformView.BackgroundTintList =
                    Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);
#elif WINDOWS
                handler.PlatformView.BorderThickness = new Microsoft.UI.Xaml.Thickness(0);
#endif
            });
        }
    }
}
