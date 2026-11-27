using System.Diagnostics;
using System.Windows;
using NetPulse.Core.Models;
using NetPulse.Core.Services;
using Screen = System.Windows.Forms.Screen;

namespace NetPulse.App.Views;

public partial class UpdateNotificationWindow : Window
{
    private readonly UpdateManifest _manifest;
    private readonly ISettingsService _settingsService;
    private readonly IUpdateService _updateService;

    public UpdateNotificationWindow(
        UpdateCheckResult result,
        ISettingsService settingsService,
        IUpdateService updateService)
    {
        InitializeComponent();
        _manifest = result.Manifest!;
        _settingsService = settingsService;
        _updateService = updateService;

        VersionBadge.Text = $"v{_manifest.LatestVersion}";
        VersionSummary.Text = $"NetPulse.mir {_manifest.LatestVersion} is available (installed: v{result.InstalledVersion}).";
        ReleaseNotesText.Text = string.IsNullOrWhiteSpace(_manifest.ReleaseNotes.Summary)
            ? $"Released {_manifest.ReleaseDate}"
            : _manifest.ReleaseNotes.Summary;

        Loaded += (_, _) =>
        {
            var wa = (Screen.PrimaryScreen ?? Screen.AllScreens[0]).WorkingArea;
            var source = PresentationSource.FromVisual(this);
            double dpi = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            Left = (wa.Right / dpi) - ActualWidth - 12;
            Top = (wa.Bottom / dpi) - ActualHeight - 12;
        };
    }

    private void OnUpdateNowClick(object sender, RoutedEventArgs e)
    {
        if (_updateService.IsValidDownloadUrl(_manifest.DownloadUrl))
        {
            try
            {
                Process.Start(new ProcessStartInfo(_manifest.DownloadUrl) { UseShellExecute = true });
            }
            catch { }
        }
        Close();
    }

    private void OnRemindLaterClick(object sender, RoutedEventArgs e)
    {
        var updated = _settingsService.Current.Clone();
        updated.DismissedUpdateVersion = _manifest.LatestVersion;
        updated.DismissedUpdateUntilUtc = DateTimeOffset.UtcNow.AddHours(24);
        _settingsService.Save(updated);
        Close();
    }
}
