// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../../LICENSE-DESIGN.md.
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static Veil.Windows.Ui;
using static Veil.Windows.Strings;

namespace Veil.Windows;

internal sealed partial class SettingsWindow
{
    StackPanel Section(string title, string? hint = null)
    {
        var section = new StackPanel();
        var caption = Label(L(title), 18, Ink, true).Space(0, 0, 0, 8);
        caption.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayTypeface");
        caption.TextWrapping = TextWrapping.Wrap;
        Form.Put(caption);
        if (!string.IsNullOrEmpty(hint)) Note(Form, hint);
        Form.Put(new Border
        {
            Background = (Brush)FindResource("Panel"),
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 4, 16, 4),
            Child = section
        }.Space(0, 4, 0, 24));
        return section;
    }

    static void Divide(StackPanel section)
    {
        if (section.Children.Count > 0) section.Put(new Border { Background = Line, Height = 1 });
    }

    static TextBlock Wrap(string text, double size = 14, Brush? ink = null, bool localize = true)
    {
        var block = Label(localize ? L(text) : text, size, ink);
        block.TextWrapping = TextWrapping.Wrap;
        return block;
    }
    static StackPanel Description(string title, string? hint, bool localize = true)
    {
        var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        copy.Put(Wrap(title, localize: localize));
        if (!string.IsNullOrWhiteSpace(hint)) copy.Put(Wrap(hint, 13, Quiet, localize).Space(0, 4, 0, 0));
        return copy;
    }
    static void Identify(Control c, string title, string? hint, bool localize = true)
    {
        AutomationProperties.SetName(c, localize ? L(title) : title);
        if (hint != null) AutomationProperties.SetHelpText(c, localize ? L(hint) : hint);
    }

    void Changed(WaveAction reaction = WaveAction.Select)
    {
        if (!IsLoaded) return;
        RestoreNotice();
        Silk.React(reaction);
    }

    CheckBox Toggle(StackPanel section, string title, string? hint, bool value, Action<bool> set, bool localize = true)
    {
        Divide(section);
        var box = new CheckBox
        {
            Tag = "Setting",
            Content = Description(title, hint, localize),
            IsChecked = value,
            Padding = new Thickness(0, 8, 20, 8),
            MinHeight = 48,
            Margin = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        Identify(box, title, hint, localize);
        box.Checked += Toggled;
        box.Unchecked += Toggled;
        void Toggled(object sender, RoutedEventArgs args)
        {
            if (args.OriginalSource != box) return;
            Changed(WaveAction.Mode);
            set(box.IsChecked == true);
        }
        return section.Put(box);
    }
    static void SettingRow(StackPanel section, string title, string? hint, Control control)
    {
        Divide(section);
        var grid = section.Put(Columns(-1, 0));
        grid.MinHeight = 56;
        var description = grid.Put(Description(title, hint).Space(0, 12, 16, 12));
        control.VerticalAlignment = VerticalAlignment.Center;
        grid.Put(control.Space(0, 8, 0, 8), 1);
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        // Reflow the existing controls so a resize never discards edits or focus.
        grid.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            bool stack = e.NewSize.Width < 360 && control is not TextBox { Width: <= 128 };
            if (stack == (Grid.GetRow(control) == 1)) return;
            Grid.SetRow(control, stack ? 1 : 0);
            Grid.SetColumn(control, stack ? 0 : 1);
            Grid.SetColumnSpan(control, stack ? 2 : 1);
            Grid.SetColumnSpan(description, stack ? 2 : 1);
            description.Margin = stack ? new Thickness(0, 12, 0, 0) : new Thickness(0, 12, 16, 12);
            if (control is ComboBox) control.Width = stack ? double.NaN : 212;
            else control.HorizontalAlignment = stack ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        };
        Identify(control, title, hint);
    }

    TextBox Field(StackPanel section, string title, string? hint, string value, Action<string> set, bool multiline = false)
    {
        var box = new TextBox
        {
            Text = value,
            MinHeight = multiline ? 88 : 36,
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            AcceptsReturn = multiline,
            MaxHeight = multiline ? 180 : 44,
            VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden
        };
        if (title is not ("Название" or "Название группы" or "Имя сервера" or "Метки" or "Часть названия" or "Поиск сервера"))
            box.FlowDirection = FlowDirection.LeftToRight;
        bool number = !multiline && (title.Contains("MTU") || title.StartsWith("Порт"));
        if (number) SettingRow(section, title, hint, box);
        else
        {
            Divide(section);
            section.Put(Description(title, hint).Space(0, 12, 0, 8));
            section.Put(box.Space(0, 0, 0, 12));
            Identify(box, title, hint);
        }
        box.TextChanged += (_, _) => { RestoreNotice(); set(box.Text); };
        box.GotKeyboardFocus += (_, _) => Silk.React(WaveAction.Search);
        return box;
    }

    ComboBox Pick(StackPanel section, string title, string? hint, string[] items, int selected, Action<int> set, bool localizeItems = true)
    {
        var box = new ComboBox
        {
            ItemsSource = localizeItems ? items.Select(L).ToArray() : items,
            SelectedIndex = Math.Clamp(selected, -1, items.Length - 1),
            Width = 212,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        SettingRow(section, title, hint, box);
        box.ToolTip = box.SelectedItem;
        box.DropDownOpened += (_, _) =>
        {
            if (!Motion.GetEnabled(box)) return;
            if (box.Template.FindName("PART_Popup", box) is Popup { Child: FrameworkElement panel })
                Motion.Reveal(panel, -4, .4, 145);
        };
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex < 0) return;
            box.ToolTip = box.SelectedItem;
            Changed(WaveAction.Filter);
            set(box.SelectedIndex);
        };
        return box;
    }

    Button Command(StackPanel section, string title, string? hint, string label, Action run)
    {
        var button = ActionButton(L(title), L(label), run, "Soft");
        button.Height = 36;
        button.MinWidth = 100;
        button.MaxWidth = 204;
        button.Padding = new Thickness(16, 0, 16, 0);
        SettingRow(section, title, hint, button);
        return button;
    }

    void Note(StackPanel section, string text, Brush? color = null, bool localize = true) =>
        section.Put(Wrap(text, 13, color ?? Quiet, localize).Space(0, 4, 0, 8));
}
