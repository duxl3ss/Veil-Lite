using System.Diagnostics;
using System.Windows;
using static Veil.Windows.Strings;
using static Veil.Windows.Ui;

namespace Veil.Windows;

public partial class MainWindow
{
    CancellationTokenSource? releases;
    string? offeredTag;

    internal static TimeSpan NextReleaseCheck(DateTimeOffset now, DateTimeOffset? previous)
    {
        var minimum = TimeSpan.FromSeconds(15);
        if (previous is not { } last || last > now) return minimum;
        var remaining = TimeSpan.FromDays(1) - (now - last);
        return remaining > minimum ? remaining : minimum;
    }

    // Only one check loop. Never run in preview, tests or on the startup path.
    void SyncReleases()
    {
        if (preview || exiting || !lib.General.CheckForReleases)
        {
            releases?.Cancel();
            releases = null;
            OfferRelease(null);
            return;
        }
        if (releases != null) return;
        releases = new CancellationTokenSource();
        _ = WatchReleases(releases);
    }

    async Task WatchReleases(CancellationTokenSource owner)
    {
        using (owner)
        {
            try
            {
                while (!owner.IsCancellationRequested)
                {
                    await Task.Delay(NextReleaseCheck(DateTimeOffset.UtcNow, lib.LastReleaseCheck), owner.Token);
                    while (Busy) await Task.Delay(TimeSpan.FromSeconds(5), owner.Token);
                    lib.LastReleaseCheck = DateTimeOffset.UtcNow;
                    var tag = await GitHubReleases.CheckAsync(owner.Token,
                        active != null && !lib.Tun ? engine.ActivePort : null);
                    if (owner == releases && tag != null) OfferRelease(tag);
                }
            }
            catch (OperationCanceledException) when (owner.IsCancellationRequested) { }
            finally { if (owner == releases) releases = null; }
        }
    }

    internal void OfferRelease(string? tag)
    {
        offeredTag = tag;
        ReleaseBar.Visibility = tag == null ? Visibility.Collapsed : Visibility.Visible;
        if (tag == null) return;
        ReleaseText.Text = F("Доступна версия {0}", tag);
        ReleasePage.Content = "GitHub ↗";
        Hint(ReleasePage, L("Открыть") + " · " + GitHubReleases.Page(tag));
        ReleaseLater.Content = Symbol("close", 16, Quiet);
        Hint(ReleaseLater, L("Закрыть"));
    }

    void DismissRelease(object sender, RoutedEventArgs args)
    {
        OfferRelease(null);
        Query.Focus();
    }

    void OpenRelease(object sender, RoutedEventArgs args)
    {
        if (preview || offeredTag == null) return;
        var page = GitHubReleases.Page(offeredTag);
        try { Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception) { Alert("Не удалось открыть GitHub"); }
    }
}
