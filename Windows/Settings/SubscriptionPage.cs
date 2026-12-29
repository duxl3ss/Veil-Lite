namespace Veil.Windows;

internal sealed partial class SettingsWindow
{
    internal bool? RegisterLinks { get; private set; }

    void SubscriptionsPage()
    {
        var links = Section("Подписки");
        var linkState = LinkRegistration.Unused;
        try { if (!host.IsPreview) linkState = SubscriptionLinks.Registration; }
        catch { linkState = LinkRegistration.Other; }
        Toggle(links, "Открывать ссылки veil:// в Veil Lite",
            linkState == LinkRegistration.Other ? "Ссылки veil:// уже открывает другое приложение"
                : "Перед загрузкой подписки Veil Lite запросит подтверждение",
            RegisterLinks ?? linkState == LinkRegistration.Ours, value => RegisterLinks = value)
            .IsEnabled = !host.IsPreview && linkState != LinkRegistration.Other;
    }
}
