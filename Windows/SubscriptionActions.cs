// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../LICENSE-DESIGN.md.
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static Veil.Windows.Strings;
using static Veil.Windows.Ui;

namespace Veil.Windows;

public partial class MainWindow
{
    string? testingSource, refreshingSource;
    event Action? SourceTasksChanged;

    // A header may be recycled while a task is running. Its current source ID,
    // not the title, filtered list or selected server, owns the stop button.
    (string Label, bool Running, bool Enabled) SourceTaskState(Source source, bool refresh)
    {
        var job = refresh ? refreshing : testing;
        bool running = job != null && (refresh ? refreshingSource : testingSource) == source.Id;
        bool enabled = running || (job == null && (refresh ? source.Url != null : source.Servers.Count > 0));
        string title = refresh
            ? running ? "Отменить обновление" : "Обновить подписку"
            : running ? "Отменить проверку пинга" : "Проверить пинг";
        return (L(title), running, enabled);
    }

    void RunSourceTask(string sourceId, bool refresh)
    {
        var source = lib.Sources.FirstOrDefault(s => s.Id == sourceId);
        if (source == null) return;
        var state = SourceTaskState(source, refresh);
        if (!state.Enabled) return;
        if (state.Running) (refresh ? refreshing : testing)?.Cancel();
        else if (refresh) _ = Refresh([source], source.Id);
        else _ = Ping([.. source.Servers], source.Id);
    }

    void AddSourceTask(Menu menu, Source source, bool refresh)
    {
        var state = SourceTaskState(source, refresh);
        menu.Add(state.Label, () =>
        {
            // A task can finish while the menu is open. A stale Cancel must not restart it.
            if (state.Running == SourceTaskState(source, refresh).Running)
                RunSourceTask(source.Id, refresh);
        }, enabled: state.Enabled);
    }

    Button SourceTaskButton(Source source, bool refresh)
    {
        var glyph = refresh ? "refresh" : "ping";
        var button = IconButton(glyph, "", () => RunSourceTask(source.Id, refresh), small ? 30 : 34);
        bool running = false;
        void Sync()
        {
            var state = SourceTaskState(source, refresh);
            button.IsEnabled = state.Enabled;
            Hint(button, $"{state.Label} · {SourceTitle(source)}");
            if (state.Running == running) return;
            running = state.Running;
            var icon = Symbol(running ? "stop" : glyph, 18, running ? Ice : Quiet);
            button.Content = icon;
            if (button.IsVisible && Motion.GetEnabled(button)) Motion.Grow(icon, .84);
        }

        button.Loaded += (_, _) => { SourceTasksChanged += Sync; Sync(); };
        button.Unloaded += (_, _) => SourceTasksChanged -= Sync;
        button.MouseEnter += (_, _) =>
        {
            if (!button.IsEnabled || running || !Motion.GetEnabled(button)) return;
            if (refresh) Motion.Turn((UIElement)button.Content, -22);
            else Motion.Grow((UIElement)button.Content, .84);
        };
        return button;
    }

    void EditSource(Source source)
    {
        var initial = SourceTitle(source);
        var title = new TextBox { Text = initial, MaxLength = 120 };
        AutomationProperties.SetName(title, L("Название"));
        CheckBox Option(string label, bool value) => new()
        {
            Tag = "Setting", Content = L(label), IsChecked = value, MinHeight = 40,
            Padding = new Thickness(0, 4, 12, 4)
        };
        var pinned = Option("Закрепить источник", source.Pinned);
        var collapsed = Option("Свернуть раздел", lib.Collapsed.Contains(source.Id));
        var cancel = new Button { Content = L("Отмена"), IsCancel = true };
        var save = new Button { Content = L("Сохранить"), IsDefault = true, Style = (Style)FindResource("White") };
        var actions = Row(cancel, save.Space(12));
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        var dialog = Sheet($"{L("Настройки")} · {initial}",
            Label(L("Название"), 13, Quiet).Space(0, 0, 0, 4), title,
            pinned.Space(0, 12), collapsed, actions.Space(0, 16));
        dialog.Loaded += (_, _) => { title.Focus(); title.SelectAll(); };
        title.TextChanged += (_, _) => save.IsEnabled = DisplayName.From(title.Text).Text.Length > 0;
        save.Click += (_, _) => dialog.DialogResult = true;
        if (dialog.ShowDialog() != true) return;

        // A refresh may have replaced this subscription while the dialog was open.
        int index = lib.Sources.FindIndex(s => s.Id == source.Id);
        if (index < 0) return;
        var latest = lib.Sources[index];
        string name = title.Text.Trim();
        lib.Sources[index] = latest with
        {
            Name = name == initial ? latest.Name : name,
            Pinned = pinned.IsChecked == true
        };
        if (collapsed.IsChecked == true) lib.Collapsed.Add(source.Id);
        else lib.Collapsed.Remove(source.Id);
        Render(true);
        Fabric.React(WaveAction.Save);
    }
}
