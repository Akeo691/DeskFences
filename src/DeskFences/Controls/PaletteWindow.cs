using DeskFences.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace DeskFences.Controls;

/// <summary>Busca global: filtra o que já está em memória (desktop e portais).</summary>
static class PaletteWindow
{
    sealed record Hit(string Key, string Name, string Where)
    {
        public override string ToString() => $"{Name}   ·   {Where}";
    }

    static Window? window;

    public static void Toggle(FenceManager manager)
    {
        if (window is not null) { window.Close(); return; }

        // Cercas que escondem os nomes no modo privacidade ficam fora da busca.
        var shown = manager.Settings.Fences.Where(f => !((manager.Settings.Privacy || f.AlwaysPrivate) && f.MaskNames)).ToList();
        var all = shown
            .SelectMany(f => manager.ItemsOf(f).Select(i => new Hit(i.Key, i.Name, f.Title)))
            .OrderBy(h => h.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var box = new TextBox { PlaceholderText = shown.Count < manager.Settings.Fences.Count ? "Buscar (itens ocultos pela privacidade ficam de fora)" : "Buscar em todas as cercas e portais", FontSize = 16 };
        var list = new ListView { SelectionMode = ListViewSelectionMode.Single, IsItemClickEnabled = true };
        var panel = new Grid { Padding = new(12), RowSpacing = 8, RowDefinitions = { new() { Height = GridLength.Auto }, new() } };
        Grid.SetRow(list, 1);
        panel.Children.Add(box);
        panel.Children.Add(list);

        void Filter()
        {
            var words = box.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            list.ItemsSource = all.Where(h => words.All(w => h.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
                .OrderBy(h => words.Length > 0 && !h.Name.StartsWith(words[0], StringComparison.CurrentCultureIgnoreCase)).Take(50).ToList();
            list.SelectedIndex = 0;
        }
        Filter();

        var opened = window = Dialogs.Show("Busca do DeskFences", panel, 640, 460);
        ((OverlappedPresenter)opened.AppWindow.Presenter).SetBorderAndTitleBar(true, false);
        opened.AppWindow.IsShownInSwitchers = false;
        var closing = false;
        void Close()
        {
            if (closing) return;
            closing = true;
            opened.Close();
        }
        void Open(object? item)
        {
            if (item is not Hit hit) return;
            manager.Open(hit.Key, 0);
            Close();
        }

        box.TextChanged += (_, _) => Filter();
        box.PreviewKeyDown += (_, e) =>
        {
            var count = list.Items.Count;
            if (e.Key == VirtualKey.Down && count > 0) list.SelectedIndex = Math.Min(count - 1, list.SelectedIndex + 1);
            else if (e.Key == VirtualKey.Up && count > 0) list.SelectedIndex = Math.Max(0, list.SelectedIndex - 1);
            else if (e.Key == VirtualKey.Enter) Open(list.SelectedItem);
            else if (e.Key == VirtualKey.Escape) Close();
            else return;
            if (!closing) list.ScrollIntoView(list.SelectedItem);
            e.Handled = true;
        };
        list.ItemClick += (_, e) => Open(e.ClickedItem);
        box.Loaded += (_, _) => box.Focus(FocusState.Programmatic);
        opened.Activated += (_, e) => { if (e.WindowActivationState == WindowActivationState.Deactivated) Close(); };
        opened.Closed += (_, _) => { closing = true; window = null; };
    }
}
