// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../../LICENSE-DESIGN.md.
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static Veil.Windows.Ui;
using static Veil.Windows.Strings;

namespace Veil.Windows;

internal sealed partial class SettingsWindow : UserControl
{
    readonly MainWindow host;
    readonly WheelMotion wheel;
    Library draft;
    bool closed;
    readonly Button[] navigation = new Button[7];
    static readonly string[] Titles = ["Общие", "Туннель", "Подписки", "Дополнительно", "Правила", "Группы", "DNS"];
    static readonly string[] Symbols = ["settings", "shield", "download", "filter", "rules", "groups", "globe"];
    internal static int PageCount => Titles.Length;
    readonly double[] positions;
    bool collapsed, slim;
    internal int CurrentPage { get; private set; }

    internal SettingsWindow(MainWindow owner, Library preferences, int page, double[] offsets)
    {
        host = owner;
        positions = offsets;
        draft = preferences;
        initialMode = draft.Tun;
        initialEntry = draft.Entry;
        originalGroups = draft.Routing.Groups.Select(g => g.Id).ToHashSet();
        InitializeComponent();
        wheel = new WheelMotion(Scroll);
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(UiCulture.IetfLanguageTag);
        FlowDirection = Appearance.Direction;
        Wordmark.FlowDirection = VersionTag.FlowDirection = FlowDirection.LeftToRight;
        Wordmark.HorizontalAlignment = VersionTag.HorizontalAlignment = HorizontalAlignment.Left;
        Shield.Data = Logo;
        VersionTag.Text = $"{App.DisplayName}  ·  {AppVersion}";
        BackBtn.Click += (_, _) => Close();
        Fold.Click += (_, _) => { collapsed = !collapsed; ResizeSettings(); };
        Chrome.Put(IconButton("min", L("Свернуть"), () => host.WindowState = WindowState.Minimized, 46));
        Chrome.Put(IconButton("max", L("Развернуть"), () =>
            host.WindowState = host.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, 46));
        Chrome.Put(IconButton("close", L("Закрыть"), host.Close, 46));
        foreach (Button b in Chrome.Children) b.Height = 38;
        ApplyBtn.Click += (_, _) => Commit();
        CancelBtn.Click += (_, _) => Close();
        SizeChanged += (_, _) => ResizeSettings();
        IsVisibleChanged += (_, _) => SyncAnimation();
        Loaded += (_, _) =>
        {
            if (closed) return;
            host.StateChanged += HostStateChanged;
            SystemParameters.StaticPropertyChanged += PreferenceChanged;
            ResizeSettings();
            SyncAnimation();
            navigation[CurrentPage].Focus();
            if (Motion.GetEnabled(this)) Motion.Reveal(Form, 6, .54, 185);
        };
        Unloaded += (_, _) =>
        {
            host.StateChanged -= HostStateChanged;
            SystemParameters.StaticPropertyChanged -= PreferenceChanged;
            Silk.Update(WaveScene.Idle, false);
        };
        BuildNav();
        ShowPage(page);
    }

    internal void Close()
    {
        if (closed) return;
        positions[CurrentPage] = Scroll.VerticalOffset;
        closed = true;
        Silk.Update(WaveScene.Idle, false);
        if (!committed) host.RestoreAppearance();
        host.DismissSettings(this);
    }

    void HostStateChanged(object? sender, EventArgs e)
    {
        UpdateChrome();
        SyncAnimation();
    }

    void UpdateChrome()
    {
        bool full = host.WindowState == WindowState.Maximized;
        var minimize = (Button)Chrome.Children[0];
        var maximize = (Button)Chrome.Children[1];
        var close = (Button)Chrome.Children[2];
        minimize.Content = Symbol("min", 14, Ink);
        maximize.Content = Symbol(full ? "restore" : "max", 14, Ink);
        close.Content = Symbol("close", 14, Ink);
        Hint(minimize, L("Свернуть"));
        Hint(maximize, L(full ? "Восстановить" : "Развернуть"));
        Hint(close, L("Закрыть"));
    }

    MessageBoxOptions DialogDirection => FlowDirection == FlowDirection.RightToLeft
        ? MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading : MessageBoxOptions.None;

    void PreferenceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation)) SyncAnimation();
    }

    void SyncAnimation()
    {
        var enabled = IsVisible && !closed && host.WindowState != WindowState.Minimized &&
            SystemParameters.ClientAreaAnimation && !draft.ReduceMotion;
        Motion.SetEnabled(this, enabled);
        Silk.Update(CurrentPage switch
        {
            1 => WaveScene.Tunnel,
            2 => WaveScene.Refreshing,
            4 or 5 => WaveScene.ConnectedTun,
            6 => WaveScene.Connected,
            _ => WaveScene.Idle
        }, enabled);
        if (!enabled) Travel.BeginAnimation(TranslateTransform.YProperty, null);
    }

    void ResizeSettings()
    {
        bool narrow = ActualWidth < 760;
        var compact = collapsed || narrow;
        Fold.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        MiniMark.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        if (compact != slim)
        {
            slim = compact;
            BuildNav();
        }
        bool tight = ActualWidth < 640;
        bool small = ActualWidth < 516;
        var side = tight ? 16 : 32;
        Form.Margin = new Thickness(side, 4, side - 4, 12);
        PageTitle.Margin = new Thickness(side - 8, 24, 16, 0);
        Heading.FontSize = tight ? 26 : 30;
        Silk.Opacity = tight ? .35 : .72;
        FooterLayout.Margin = tight ? new Thickness(12) : new Thickness(24, 16, 24, 16);
        Grid.SetColumnSpan(Notice, tight ? 2 : 1);
        Grid.SetRow(FooterActions, tight ? 1 : 0);
        Grid.SetRowSpan(FooterActions, tight ? 1 : 2);
        Notice.Margin = tight ? new Thickness(0, 0, 0, 8) : new Thickness(0, 0, 12, 0);
        ApplyBtn.MinWidth = small ? 96 : 120;
        CancelBtn.MinWidth = small ? 72 : 88;
        CancelBtn.Margin = new Thickness(0, 0, small ? 8 : 12, 0);
        ApplyBtn.Padding = new Thickness(small ? 8 : 16, 8, small ? 8 : 16, 8);
        CancelBtn.Padding = new Thickness(small ? 6 : 10, 6, small ? 6 : 10, 6);
    }

    void BuildNav()
    {
        Nav.Children.Clear();
        Rail.Width = new GridLength(slim ? 68 : 212);
        Wordmark.Visibility = ReleaseInfo.Visibility = slim ? Visibility.Collapsed : Visibility.Visible;
        FooterCredit.Visibility = slim ? Visibility.Visible : Visibility.Collapsed;
        Fold.Content = Symbol("panel", 18, Quiet);
        UpdateChrome();
        Hint(BackBtn, L("Назад") + " (Esc)");
        Hint(Fold, L(slim ? "Развернуть меню" : "Свернуть меню"));
        AutomationProperties.SetName(this, L("Настройки") + " · " + App.DisplayName);
        CancelBtn.Content = L("Отмена");
        ApplyBtn.Content = L("Сохранить");
        for (int i = 0; i < navigation.Length; i++)
        {
            if (i == 4)
            {
                if (slim) Nav.Put(new Border { Background = Line, Height = 1 }.Space(8, 21, 8, 22));
                else Nav.Put(Label(L("Маршрутизация"), 12, Dim).Space(12, 16, 0, 8)).Height = 20;
            }
            int index = i;
            var button = ActionButton(L(Titles[i]), "", () => ShowPage(index));
            button.Height = 40;
            button.Padding = new Thickness(slim ? 0 : 12, 0, 0, 0);
            button.HorizontalContentAlignment = slim ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            button.ToolTip = L(Titles[i]) + $"  ·  Ctrl+{i + 1}";
            button.PreviewKeyDown += (_, e) =>
            {
                int next = e.Key switch { Key.Down => (index + 1) % 7, Key.Up => (index + 6) % 7, Key.Home => 0, Key.End => 6, _ => -1 };
                if (next >= 0) { ShowPage(next); navigation[next].Focus(); e.Handled = true; }
            };
            navigation[i] = Nav.Put(button.Space(0, 0, 0, 4));
        }
        UpdateNav(false);
    }

    void UpdateNav(bool animate)
    {
        for (int i = 0; i < navigation.Length; i++)
        {
            var color = i == CurrentPage ? Ice : Quiet;
            var glyph = Symbol(Symbols[i], 18, color);
            if (slim) navigation[i].Content = glyph;
            else
            {
                var cell = Columns(20, -1);
                cell.Put(glyph);
                cell.Put(Label(L(Titles[i]), 14, i == CurrentPage ? Ink : Quiet, i == CurrentPage).Space(12, 0, 8), 1);
                navigation[i].Content = cell;
            }
        }
        double previous = Travel.Y;
        double next = 44 * CurrentPage + (CurrentPage >= 4 ? 44 : 0);
        Travel.Y = next;
        Travel.BeginAnimation(TranslateTransform.YProperty, animate ? Motion.Tween(previous, next, 200) : null);
    }

    internal void ShowPage(int page)
    {
        bool changed = page != CurrentPage;
        if (Scroll.IsLoaded) positions[CurrentPage] = Scroll.VerticalOffset;
        CurrentPage = page;
        if (changed && Nav.IsKeyboardFocusWithin) navigation[page].Focus();
        SyncAnimation();
        bool animate = changed && Motion.GetEnabled(this);
        UpdateNav(animate);
        Heading.Text = L(Titles[page]);
        Hint(Heading, Heading.Text);
        RestoreNotice();
        RenderPage(positions[page]);
        if (animate)
        {
            Motion.Reveal(Heading, 4, .58, 160);
            Motion.Reveal(Form, 7, .52, 200);
            Silk.React(WaveAction.Filter);
        }
    }

    void RenderPage(double offset)
    {
        wheel.Stop();
        Form.Children.Clear();
        switch (CurrentPage)
        {
            case 0: GeneralPage(); break;
            case 1: TunnelPage(); break;
            case 2: SubscriptionsPage(); break;
            case 3: AdvancedPage(); break;
            case 4: RulesPage(); break;
            case 5: GroupsPage(); break;
            case 6: DnsPage(); break;
        }
        Scroll.ScrollToVerticalOffset(offset);
    }

    void Redraw()
    {
        string focus = Keyboard.FocusedElement is FrameworkElement element ? AutomationProperties.GetName(element) : "";
        double offset = Scroll.VerticalOffset;
        RenderPage(offset);
        if (focus.Length > 0) FindFocus(Form, focus)?.Focus();
        Scroll.ScrollToVerticalOffset(offset);
    }
    static FrameworkElement? FindFocus(DependencyObject node, string key)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<FrameworkElement>())
        {
            if (child.Focusable && child.IsEnabled && AutomationProperties.GetName(child) == key) return child;
            if (FindFocus(child, key) is { } result) return result;
        }
        return null;
    }

    internal void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true }) return;
        if (e.Key == Key.Escape) { e.Handled = true; Close(); return; }
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        if (e.Key == Key.S) { e.Handled = true; Commit(); return; }
        int index = e.Key switch
        {
            Key.Tab => (CurrentPage + (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 6 : 1)) % 7,
            >= Key.D1 and <= Key.D7 => e.Key - Key.D1,
            _ => -1
        };
        if (index >= 0) { e.Handled = true; ShowPage(index); navigation[index].Focus(); }
    }

    void Error(string text)
    {
        Notice.Text = L(text);
        Notice.Foreground = Coral;
        Silk.React(WaveAction.Error);
        DialogMotion.FadeIn(Notice);
    }

    void RestoreNotice()
    {
        Notice.Foreground = Quiet;
        Notice.Text = host.IsConnected && CurrentPage is 1 or 4 or 5 or 6
            ? L("Изменения сети потребуют переподключения") : "";
    }
}
