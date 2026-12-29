// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../../LICENSE-DESIGN.md.
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using static Veil.Windows.Ui;
using static Veil.Windows.Strings;

namespace Veil.Windows;

internal sealed class ImportWindow : Window
{
    private readonly StackPanel form = new();
    private readonly TextBox input = new()
    {
        FlowDirection = FlowDirection.LeftToRight,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        Height = 108,
        VerticalContentAlignment = VerticalAlignment.Top,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        MaxLength = 16 * 1024 * 1024,
        UndoLimit = 12
    };
    private readonly TextBox name = new() { Height = 40, MaxLength = 128 };
    private readonly RadioButton subscription = Choice(L("Подписка"));
    private readonly RadioButton proxy = Choice(L("HTTP-прокси"));
    private readonly TextBlock destination = Note("", Quiet);
    private readonly TextBlock error = Note("", Coral);
    private readonly DialogProgress progress = new();
    private readonly Button add;
    private readonly StackPanel privacy = new();
    private readonly StackPanel choice;
    private readonly bool edit;
    private string SubmitLabel => edit ? L("Сохранить") : L("Добавить");
    private bool canSubmit;
    private CancellationTokenSource? operation;

    public Source? Result { get; private set; }

    public ImportWindow(string initial = "", bool edit = false, string? title = null)
    {
        this.edit = edit;
        SetResourceReference(StyleProperty, "Surface");
        FlowDirection = Appearance.Direction;
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(UiCulture.IetfLanguageTag);
        Title = App.DisplayName;
        Width = Math.Min(536, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            int dark = 1, caption = 0x00131110;
            DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
            DwmSetWindowAttribute(handle, 35, ref caption, sizeof(int));
        };

        var root = new DockPanel();
        Content = root;
        DialogMotion.Enter(this, root);
        var actions = Columns(-1, 0, 0).Space(24, 16, 24, 20);
        actions.Put(progress.Space(0, 0, 12));
        add = ActionButton(SubmitLabel, SubmitLabel, async () => await SubmitAsync(), "White");
        add.MinWidth = 116;
        add.IsDefault = true;
        add.ToolTip = $"{SubmitLabel} (Ctrl+Enter)";
        var cancel = ActionButton(L("Отмена"), L("Отмена"), Close);
        cancel.IsCancel = true;
        actions.Put(cancel.Space(0, 0, 12), 1);
        actions.Put(add, 2);
        var footer = new Border { Child = actions, BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer
        {
            Content = form.Space(24, 12, 24, 20),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });

        form.Put(Label(edit ? L("Изменить сервер") : L("Добавить серверы"), 24, Ink, true).Space(0, 0, 0, 20));
        form.Put(Field(input, L("Ссылка или конфигурация"), edit
            ? L("Ссылка или JSON одного сервера") : L("Адрес подписки, JSON или ссылки по одной в строке")));
        var tools = Columns(-1, -1, -1).Space(0, 8, 0, 20);
        tools.Put(Tool("\uE77F", L("Вставить"), Paste).Space(0, 0, 4));
        var open = Tool("\uE8E5", L("Из файла"), async () => await PickFileAsync());
        open.ToolTip = L("Конфигурация или изображение с QR-кодом");
        tools.Put(open.Space(4, 0, 4), 1);
        var scan = Tool("\uE722", L("Камера"), async () => await ReadAsync(() => QrCodec.ScanAsync(this)));
        scan.ToolTip = L("Сканировать QR-код камерой");
        tools.Put(scan.Space(4), 2);
        form.Put(tools);
        form.Put(Field(name, L("Название"), L("Необязательно")));
        if (edit) name.Text = title ?? "";
        choice = form.Put(Row(subscription, proxy.Space(20)).Space(0, 16));
        form.Put(privacy.Space(0, 12));
        var disclosure = privacy.Put(Columns(16, 8, -1));
        var link = disclosure.Put(Symbol("link", 16, Ice).Space(0, 2));
        link.VerticalAlignment = VerticalAlignment.Top;
        disclosure.Put(destination, 2);
        form.Put(error.Space(0, 12));
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Assertive);
        input.TextChanged += (_, _) => Detect();
        subscription.Checked += (_, _) => ModeChanged();
        proxy.Checked += (_, _) => ModeChanged();
        input.Text = initial;
        Detect();
        Loaded += (_, _) => input.Focus();
        Closed += (_, _) => operation?.Cancel();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                if (!e.IsRepeat && add.IsEnabled) _ = SubmitAsync();
            }
        };
    }

    private static RadioButton Choice(string title) => new()
    {
        Content = title,
        Foreground = Ink,
        VerticalContentAlignment = VerticalAlignment.Center,
        GroupName = "HttpRole"
    };

    private static TextBlock Note(string text, Brush color)
    {
        var label = Label(text, 13, color);
        label.TextWrapping = TextWrapping.Wrap;
        label.TextTrimming = TextTrimming.None;
        label.LineHeight = 19;
        return label;
    }

    private static Button Tool(string glyph, string title, Action run)
    {
        var icon = Label(glyph, 16, Quiet);
        icon.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        var button = ActionButton(title, Row(icon, Label(title).Space(8)), run, "Soft");
        button.Height = 36;
        button.Padding = new Thickness(4);
        return button;
    }

    private static StackPanel Field(TextBox field, string caption, string placeholder)
    {
        var group = new StackPanel();
        group.Put(Label(caption, 13, Quiet).Space(0, 0, 0, 8));
        var grid = group.Put(new Grid());
        grid.Put(field);
        AutomationProperties.SetName(field, caption);
        var prompt = grid.Put(Note(placeholder, Dim).Space(12, 10, 12));
        prompt.IsHitTestVisible = false;
        prompt.VerticalAlignment = VerticalAlignment.Top;
        field.TextChanged += (_, _) => prompt.Visibility = field.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        return group;
    }

    private void Detect()
    {
        var text = input.Text.Trim();
        var url = ProfileImport.SubscriptionUrl(text, out bool asSubscription);
        DialogMotion.Show(choice, !edit && url != null && text.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        destination.Text = url == null ? "" : F("После нажатия «Добавить» запрос уйдёт напрямую на {0}.",
            url.IsDefaultPort ? url.IdnHost : $"{url.IdnHost}:{url.Port}");
        subscription.IsChecked = !edit && asSubscription;
        proxy.IsChecked = !asSubscription;
        bool deepLink = text.StartsWith("veil://", StringComparison.OrdinalIgnoreCase);
        bool blocked = edit && (asSubscription || deepLink);
        bool insecure = (deepLink && url == null) ||
            (text.Length <= 65535 && text.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
             && !text.Any(char.IsWhiteSpace) && Uri.TryCreate(text, UriKind.Absolute, out var plain)
             && !ProfileParser.LooksLikeHttpProxy(text, plain));
        canSubmit = text.Length != 0 && !blocked && !insecure;
        add.IsEnabled = canSubmit && operation == null;
        if (blocked || insecure)
        {
            privacy.Visibility = Visibility.Collapsed;
            ShowError(L(insecure ? ProfileImport.InvalidUrl : "Здесь можно изменить только один сервер. Для подписки откройте «Добавить»."));
        }
        else ModeChanged();
    }

    private void ModeChanged()
    {
        error.Visibility = Visibility.Collapsed;
        DialogMotion.Show(privacy, subscription.IsChecked == true);
    }

    private void Paste()
    {
        try { Fill(Clipboard.GetText()); }
        catch (ExternalException) { ShowError(L("Не удалось открыть буфер обмена.")); }
    }

    private void Fill(string? text)
    {
        if (text == null) return;
        if (string.IsNullOrWhiteSpace(text)) { ShowError(L("Нет текста для импорта.")); return; }
        if (text.Length > input.MaxLength) { ShowError(L("Размер данных превышает 16 МБ.")); return; }
        input.Text = text.Trim();
        input.SelectAll();
        input.Focus();
    }

    private async Task PickFileAsync()
    {
        var picker = new OpenFileDialog
        {
            Title = L("Открыть конфигурацию или QR-код"),
            Filter = $"{L("Профили и QR-коды")}|*.txt;*.json;*.conf;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|{L("Все файлы")}|*.*"
        };
        if (picker.ShowDialog(this) != true) return;
        await ReadAsync(async () =>
        {
            var path = picker.FileName;
            if (Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp")
                return await Task.Run(() => QrCodec.ReadFile(path));
            if (new FileInfo(path).Length > input.MaxLength)
                throw new InvalidDataException(L("Размер профиля превышает 16 МБ."));
            return await File.ReadAllTextAsync(path, operation!.Token);
        }, L("Чтение файла…"));
    }

    // File and camera actions only fill the form. Never contact a provider before confirmation.
    private async Task ReadAsync(Func<Task<string?>> read, string? status = null)
    {
        if (operation != null) return;
        using var cts = new CancellationTokenSource();
        operation = cts;
        form.IsEnabled = add.IsEnabled = false;
        if (status != null) progress.Start(status);
        try
        {
            var text = await read();
            if (!cts.IsCancellationRequested) Fill(text);
        }
        catch (OperationCanceledException) { }
        catch (InvalidDataException ex) { ShowError(ex.Message); }
        catch (Exception) { ShowError(L("Не удалось прочитать данные. Проверьте файл или доступ к камере.")); }
        finally
        {
            operation = null;
            progress.Visibility = Visibility.Collapsed;
            form.IsEnabled = true;
            add.IsEnabled = canSubmit;
            if (IsVisible) input.Focus();
        }
    }

    private async Task SubmitAsync()
    {
        if (operation != null || !add.IsEnabled) return;
        using var cts = new CancellationTokenSource();
        operation = cts;
        form.IsEnabled = add.IsEnabled = false;
        error.Visibility = Visibility.Collapsed;
        bool fetch = !edit && subscription.IsChecked == true;
        progress.Start(fetch ? L("Загрузка подписки…") : edit ? L("Сохранение…") : L("Добавление…"));
        try
        {
            var source = await ProfileImport.ImportAsync(input.Text, name.Text, fetch, cts.Token);
            if (cts.IsCancellationRequested) return;
            if (edit && source.Servers.Count != 1)
            {
                ShowError(L("Для замены профиля укажите ровно один сервер."));
                return;
            }
            Result = source;
            DialogResult = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException) { ShowError(ex.Message); }
        catch (Exception)
        {
            ShowError(edit ? L("Не удалось сохранить сервер. Проверьте формат данных.")
                : L("Не удалось добавить серверы. Проверьте формат данных."));
        }
        finally
        {
            operation = null;
            form.IsEnabled = add.IsEnabled = true;
            progress.Visibility = Visibility.Collapsed;
            if (IsVisible) input.Focus();
        }
    }

    private void ShowError(string message)
    {
        if (error.Visibility == Visibility.Visible && error.Text == message) return;
        error.Text = message;
        if (error.Visibility == Visibility.Visible) DialogMotion.FadeIn(error);
        else DialogMotion.Show(error, true);
        error.BringIntoView();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}
