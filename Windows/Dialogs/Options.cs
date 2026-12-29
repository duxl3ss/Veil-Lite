// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../../LICENSE-DESIGN.md.
using System.Net;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using static Veil.Windows.Ui;
using static Veil.Windows.Strings;

namespace Veil.Windows;

public partial class MainWindow
{
    [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
    private static extern int SetPanelAttribute(nint window, int attribute, ref int value, int size);

    private Window OptionsPanel(string title, double width, Grid actions, UIElement body)
    {
        var panel = new Window
        {
            FlowDirection = Appearance.Direction,
            Language = Language,
            Owner = this,
            Title = App.DisplayName,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize,
            Width = Math.Min(width, SystemParameters.WorkArea.Width),
            MaxHeight = SystemParameters.WorkArea.Height,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        panel.SetResourceReference(StyleProperty, "Surface");
        Motion.Follow(panel, this);
        AutomationProperties.SetName(panel, title);
        panel.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(panel).Handle;
            int dark = 1, caption = 0x00131110;
            SetPanelAttribute(handle, 20, ref dark, sizeof(int));
            SetPanelAttribute(handle, 35, ref caption, sizeof(int));
        };
        var root = new DockPanel();
        var footer = new Border
        {
            Child = actions.Space(24, 16, 24, 20),
            BorderBrush = Line,
            BorderThickness = new Thickness(0, 1, 0, 0)
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        var form = new StackPanel().Space(24, 12, 24, 20);
        form.Put(Label(title, 24, Ink, true).Space(0, 0, 0, 20));
        form.Put(body);
        root.Put(new ScrollViewer
        {
            Content = form,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });
        panel.Content = root;
        DialogMotion.Enter(panel, root);
        return panel;
    }

    private void ShowLogs(object sender, RoutedEventArgs e)
    {
        var body = new StackPanel();
        var actions = Columns(0, -1, 0, 0);
        var panel = OptionsPanel(L("Журнал событий"), 628, actions, body);
        var search = new TextBox { MinHeight = 40 };
        Hint(search, L("Поиск в журнале") + " (Ctrl+F)");
        var placeholder = Label(L("Поиск в журнале"), 14, Quiet).Space(12);
        placeholder.IsHitTestVisible = false;
        var searchRow = body.Put(new Grid());
        searchRow.Put(search);
        searchRow.Put(placeholder);
        var entries = body.Put(new TextBox
        {
            IsReadOnly = true,
            IsUndoEnabled = false,
            TextWrapping = TextWrapping.Wrap,
            Height = Math.Min(292, SystemParameters.WorkArea.Height * .42),
            VerticalContentAlignment = VerticalAlignment.Top,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 13
        }.Space(0, 12, 0, 12));
        AutomationProperties.SetName(entries, L("События текущего запуска"));
        var summary = body.Put(new TextBlock { Foreground = Quiet, FontSize = 13, TextWrapping = TextWrapping.Wrap });
        var state = new Run();
        var mode = new Run();
        var servers = new Run();
        var count = new Run();
        summary.Inlines.Add(state);
        summary.Inlines.Add("  ·  ");
        summary.Inlines.Add(mode);
        summary.Inlines.Add(servers);
        summary.Inlines.Add(count);
        var notice = body.Put(Label("", 13, Mint).Space(0, 8));
        AutomationProperties.SetLiveSetting(notice, AutomationLiveSetting.Polite);

        void Copy(string value)
        {
            try
            {
                Clipboard.SetText(value);
                notice.Foreground = Mint;
                notice.Text = L("Скопировано в буфер обмена");
            }
            catch (ExternalException)
            {
                notice.Foreground = Coral;
                notice.Text = L("Буфер обмена занят. Повторите попытку");
            }
            DialogMotion.FadeIn(notice);
        }

        var clear = actions.Put(ActionButton(L("Очистить журнал"), L("Очистить"), () =>
        {
            log.Clear();
            search.Clear();
            notice.Text = "";
        }));
        var copy = actions.Put(ActionButton(L("Копировать видимые записи"), L("Копировать"),
            () => Copy(entries.Text), "Soft").Space(0, 0, 8), 2);
        var close = actions.Put(ActionButton(L("Закрыть"), L("Закрыть"), panel.Close, "White"), 3);
        close.IsCancel = true;
        string? last = null;
        bool hadEntries = false;
        void Refresh()
        {
            string query = search.Text.Trim();
            placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var lines = log.Select(entry => entry.Line).Where(x =>
                UiCulture.CompareInfo.IndexOf(x, query, System.Globalization.CompareOptions.IgnoreCase) >= 0).ToList();
            var text = string.Join(Environment.NewLine, lines);
            state.Text = active == null ? L("Отключено") : L("Подключено");
            state.Foreground = active == null ? Quiet : Mint;
            mode.Text = lib.Tun ? "TUN" : L("Прокси");
            mode.Foreground = lib.Tun ? Lavender : Ice;
            servers.Text = $"  ·  {L("Серверов")} {lib.All.Count()}  ·  {L("Записей")} ";
            count.Text = F("{0} из {1}", lines.Count, log.Count);
            count.Foreground = query.Length == 0 ? Quiet : lines.Count == 0 ? Amber : Ice;
            clear.IsEnabled = log.Count != 0;
            copy.IsEnabled = lines.Count != 0;
            var content = lines.Count > 0 ? text : log.Count == 0 ? L("Событий пока нет") : L("Совпадений нет");
            if (content == last) return;
            bool hasEntries = lines.Count > 0;
            if (last != null && hasEntries != hadEntries) DialogMotion.FadeIn(entries);
            hadEntries = hasEntries;
            last = content;
            bool follow = entries.VerticalOffset + entries.ViewportHeight >= entries.ExtentHeight - 1;
            entries.Foreground = lines.Count == 0 ? Quiet : Ink;
            entries.Text = content;
            if (follow) entries.ScrollToEnd();
        }

        search.TextChanged += (_, _) => { notice.Text = ""; Refresh(); };
        clear.Click += (_, _) => Refresh();
        panel.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                search.Focus();
                search.SelectAll();
                args.Handled = true;
            }
        };
        var refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        refresh.Tick += (_, _) => Refresh();
        panel.Loaded += (_, _) => { Refresh(); refresh.Start(); };
        panel.Closed += (_, _) => refresh.Stop();
        panel.ShowDialog();
    }
}
