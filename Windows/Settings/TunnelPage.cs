// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../../LICENSE-DESIGN.md.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Veil.Windows.Strings;
using static Veil.Windows.Ui;

namespace Veil.Windows;

internal sealed partial class SettingsWindow
{
    void TunnelPage()
    {
        var t = draft.Tunnel;
        var mode = Section("Подключение к сети");
        var explanation = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = Quiet };
        void ModeHint()
        {
            explanation.Text = L(draft.Tun
                ? "Трафик приложений проходит через виртуальный сетевой адаптер Windows"
                : "Работает в приложениях, которые используют системный прокси Windows");
        }
        ModeHint();
        Pick(mode, "Режим", null, ["Системный прокси", "TUN"], draft.Tun ? 1 : 0, index =>
        {
            draft.Tun = index == 1;
            ModeHint();
            DialogMotion.FadeIn(explanation);
        });
        mode.Put(explanation.Space(0, 0, 0, 8));
        RusControl(mode);

        var entries = draft.Sources.SelectMany(src => src.Servers
            .Where(s => !s.Hidden && s.Id != draft.Selected)
            .Select(s => (s.Id, Title: $"{host.ServerTitle(s)}  ·  {MainWindow.SourceTitle(src)}"))).ToArray();
        Pick(mode, "Входной сервер", "Первый узел цепочки перед выбранным сервером",
            [L("Без цепочки"), .. entries.Select(e => e.Title)],
            Array.FindIndex(entries, e => e.Id == draft.Entry) + 1,
            index => draft.Entry = index < 1 ? null : entries[index - 1].Id, localizeItems: false);

        ServiceControls(mode);
        var ports = Section("Порты и пакеты", "Локальные порты принимают подключения только с этого компьютера");
        void Number(StackPanel section, string name, string? hint, int value, Action<int> set)
        {
            var box = Field(section, name, hint, value > 0 ? value.ToString() : "",
                text => set(int.TryParse(text, out int n) ? n : 0));
            box.MaxLength = 5;
            box.TextAlignment = TextAlignment.Right;
            box.HorizontalAlignment = HorizontalAlignment.Right;
            box.Width = 108;
        }
        Number(ports, "Порт SOCKS", null, t.SocksPort, x => t.SocksPort = x);
        Number(ports, "Порт HTTP", null, t.HttpPort, x => t.HttpPort = x);
        Number(ports, "MTU для TUN", "От 1280 до 1500 байт", draft.Mtu, x => draft.Mtu = x);

        var ygg = Section("Yggdrasil");
        var options = new StackPanel();
        Toggle(ygg, "Подключить Yggdrasil", "Для серверов с IPv6-адресом из сети 200::/7",
            t.Yggdrasil, enabled =>
            {
                t.Yggdrasil = enabled;
                DialogMotion.Show(options, enabled);
            });
        ygg.Put(options);
        options.Visibility = t.Yggdrasil ? Visibility.Visible : Visibility.Collapsed;
        Field(options, "Адреса узлов", "По одному URI на строку, например tls://peer.example:443", t.Peers,
            x => t.Peers = x, multiline: true);
        Toggle(options, "Использовать входной сервер", "Для TCP, TLS и WebSocket при включённой цепочке",
            t.UseChainEntry, on => t.UseChainEntry = on);
        void Secret(string name, string value, Action<string> set)
        {
            var field = new PasswordBox
            {
                Password = value,
                MinHeight = 36,
                Padding = new Thickness(8, 4, 8, 4),
                Width = 196,
                FlowDirection = FlowDirection.LeftToRight,
                VerticalContentAlignment = VerticalAlignment.Center,
                BorderThickness = new Thickness(1),
                BorderBrush = Line,
                Background = (Brush)FindResource("Field"),
                Foreground = Ink,
                CaretBrush = Ink
            };
            SettingRow(options, name, null, field);
            field.PasswordChanged += (_, _) => { Notice.Text = ""; set(field.Password); };
            field.IsKeyboardFocusedChanged += (_, _) => Motion.Tint(field, BorderBrushProperty,
                (SolidColorBrush)(field.IsKeyboardFocused ? Ice : Line));
        }
        Secret("Закрытый ключ", t.PrivateKey, x => t.PrivateKey = x);
        Secret("Пароль соединения", t.Password, x => t.Password = x);
        Note(options, "Оба поля необязательны. Без ключа Veil Lite создаёт временный при подключении");
        Number(options, "MTU Yggdrasil", "От 1280 до 65535 байт", t.YggMtu, x => t.YggMtu = x);
    }

    void RusControl(StackPanel mode)
    {
        const string hint = RusRouting.Hint;
        var enabled = draft.Routing.RusDirect;
        var flag = CountryFlag.Create("RU", 21);
        var title = Label("RUS", 14, enabled ? Ice : Ink, true);
        var header = Columns(0, 0, -1);
        header.Put(flag);
        header.Put(title.Space(8, 0, 10), 1);
        header.Put(Wrap("Экспериментально", 13, Amber), 2);

        var box = Toggle(mode, "RUS", hint, enabled, value =>
        {
            draft.Routing.RusDirect = value;
            Motion.Tint(title, TextBlock.ForegroundProperty, (SolidColorBrush)(value ? Ice : Ink));
            if (Motion.GetEnabled(flag)) Motion.Grow(flag, .91, 150);
        });
        var caption = (StackPanel)box.Content;
        caption.Children.RemoveAt(0);
        caption.Children.Insert(0, header);
        Identify(box, "RUS", L("Экспериментально") + ". " + L(hint), localize: false);
    }

    bool managingService;
    void ServiceControls(StackPanel mode)
    {
        var state = host.IsPreview ? TunnelState.Missing : TunnelManager.State;
        bool installed = state == TunnelState.Running;
        bool repair = state == TunnelState.Repair;
        bool other = state == TunnelState.OtherUser;
        bool unavailable = !TunnelManager.PackagePresent;
        string hint = host.IsPreview ? "Недоступна в режиме просмотра"
            : host.IsConnected ? "Сначала отключите VPN"
            : other ? "Служба настроена для другого пользователя Windows"
            : installed ? "TUN готов к работе без запроса прав"
            : unavailable ? "Распакуйте все файлы Veil Lite в одну папку"
            : "Подтвердите установку один раз, чтобы включать TUN без запроса прав";
        var action = Command(mode, "Служба Veil Lite", hint,
            installed ? "Удалить" : repair ? "Восстановить" : "Установить",
            () => ManageService(installed));
        action.IsEnabled = !host.IsPreview && !host.IsConnected && !managingService && !other &&
            (installed || !unavailable);
        if (installed) action.Foreground = Coral;
        if (repair || other)
        {
            var remove = Command(mode, "Удалить службу Veil Lite", null, "Удалить", () => ManageService(true));
            remove.IsEnabled = !host.IsConnected && !managingService;
        }
    }

    async void ManageService(bool remove)
    {
        if (managingService || host.IsPreview || host.IsConnected) return;
        managingService = true;
        Silk.React(WaveAction.Mode);
        Redraw();
        bool failed = false, changed = false;
        try { changed = await Task.Run(() => TunnelManager.Manage(remove)); }
        catch { failed = true; }
        finally { managingService = false; }
        if (!IsVisible || CurrentPage != 1) return;
        Redraw();
        if (failed) Error("Не удалось изменить службу Veil Lite. Проверьте права администратора.");
        else
        {
            RestoreNotice();
            if (changed) Silk.React(WaveAction.Save);
            DialogMotion.FadeIn(Form);
        }
    }

    string? ValidateTunnel()
    {
        if (draft.Entry != null && (draft.Entry == draft.Selected || draft.Find(draft.Entry) is not { Hidden: false }))
            return "Выберите другой входной сервер или отключите цепочку";
        if (draft.Entry != null && draft.Find(draft.Selected) is { } target && !VpnEngine.SupportsExit(target))
            return "Для выхода из цепочки выберите сервер с поддержкой TCP";
        return draft.Tunnel.Validate(draft.Mtu);
    }
}
