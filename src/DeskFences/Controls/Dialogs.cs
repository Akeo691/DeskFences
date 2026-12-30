using DeskFences.Models;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using static DeskFences.Interop.Native;

namespace DeskFences.Controls;

/// <summary>Janelas comuns (recebem foco e teclado, ao contrário das cercas).</summary>
static class Dialogs
{
    public static Window Show(string title, UIElement content, int width, int height)
    {
        var window = new Window { Title = title, Content = content, SystemBackdrop = new MicaBackdrop() };
        GetCursorPos(out var p);
        var area = DisplayArea.GetFromPoint(new(p.X, p.Y), DisplayAreaFallback.Nearest).WorkArea;
        var (w, h) = (Math.Min(width, area.Width), Math.Min(height, area.Height));
        window.AppWindow.MoveAndResize(new(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
        var icon = Path.Combine(AppContext.BaseDirectory, "app.ico");
        if (File.Exists(icon)) window.AppWindow.SetIcon(icon);
        window.Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(window));
        return window;
    }

    public static void Ask(string title, string value, Action<string> accept)
    {
        var box = new TextBox { Text = value, Header = title };
        var ok = new Button { Content = "Salvar", HorizontalAlignment = HorizontalAlignment.Right };
        var panel = new StackPanel { Padding = new(20), Spacing = 12, Children = { box, ok } };
        var window = Show(title, panel, 420, 210);
        void Done()
        {
            var text = box.Text.Trim();
            window.Close();
            if (text.Length > 0 && text != value) accept(text);
        }
        ok.Click += (_, _) => Done();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter) Done();
            else if (e.Key == Windows.System.VirtualKey.Escape) window.Close();
        };
        box.Loaded += (_, _) => { box.Focus(FocusState.Programmatic); box.SelectAll(); };
    }

    // Desenhos disponíveis para os botões.
    static readonly (string Name, string Glyph)[] icons =
    [
        ("Programas", "\uE71D"), ("Pastas", "\uE8B7"), ("Documentos", "\uE8A5"), ("PDF", "\uEA90"),
        ("Planilhas", "\uE80A"), ("Apresentações", "\uE786"), ("Imagens", "\uEB9F"), ("Fotos (câmera)", "\uE722"),
        ("Vídeos", "\uE714"), ("Músicas", "\uE8D6"), ("Compactados", "\uF012"), ("Downloads", "\uE896"),
        ("Jogos", "\uE7FC"), ("Lojas", "\uE719"), ("Internet", "\uE774"), ("E-mail", "\uE715"),
        ("Conversas", "\uE8BD"), ("Utilitários", "\uE713"), ("Ferramentas", "\uE90F"), ("Código", "\uE943"),
        ("Desenho e arte", "\uE790"), ("Trabalho", "\uE821"), ("Escola", "\uE7BE"), ("Banco", "\uE825"),
        ("Compras", "\uE7BF"), ("Nuvem", "\uE753"), ("Pendrive", "\uE88E"), ("Impressão", "\uE749"),
        ("Segurança", "\uE72E"), ("Favoritos", "\uE734"), ("Saúde", "\uE95E"), ("Casa", "\uE80F"),
        ("Livros", "\uE82D"), ("Calendário", "\uE787"), ("Relógio", "\uE823"), ("Mapas", "\uE707"),
        ("Pessoas", "\uE716"), ("Gráficos", "\uE9D2"), ("Ideias", "\uEA80"), ("Carro", "\uE804"),
        ("Viagens", "\uE709"), ("Telefone", "\uE717"), ("Fones", "\uE7F6"), ("Gravações", "\uE720"),
        ("Senhas e chaves", "\uE8D7"), ("Computador", "\uE7F4"), ("Celular", "\uE8EA"), ("Cozinha", "\uED56"),
    ];

    public static void Properties(Fence fence, Action changed, Action closed, Action<Fence, int> setColumns)
    {
        var name = new TextBox { Header = "Nome", Text = fence.Title };
        name.TextChanged += (_, _) => { fence.Title = name.Text; changed(); };
        var panel = Appearance(fence, changed);
        panel.Padding = new(20);
        panel.Children.Insert(0, name);
        var icon = new ComboBox { Header = "Ícone do botão", HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var (text, glyph) in icons.Prepend(("Automático", null!)))
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            if (glyph is not null) row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16 });
            row.Children.Add(new TextBlock { Text = text });
            icon.Items.Add(new ComboBoxItem { Content = row, Tag = glyph, IsSelected = fence.Icon == glyph });
        }
        icon.SelectionChanged += (_, _) => { fence.Icon = (string?)((ComboBoxItem)icon.SelectedItem).Tag; changed(); };
        panel.Children.Insert(1, icon);
        var columns = new ComboBox { Header = "Colunas de ícones", HorizontalAlignment = HorizontalAlignment.Stretch };
        for (var n = 0; n <= 12; n++)
            columns.Items.Add(new ComboBoxItem { Content = n == 0 ? "Automático" : n == 1 ? "1 coluna" : $"{n} colunas", Tag = n, IsSelected = fence.Columns == n });
        columns.SelectionChanged += (_, _) => setColumns(fence, (int)((ComboBoxItem)columns.SelectedItem).Tag);
        panel.Children.Insert(2, columns);
        if (fence.Folder is not null) panel.Children.Insert(3, new TextBlock { Text = "Portal de: " + fence.Folder, TextWrapping = TextWrapping.Wrap });
        Show($"Propriedades: {fence.Title}", new ScrollViewer { Content = panel }, 440, 900).Closed += (_, _) => closed();
    }

    /// <summary>Controles de aparência, usados pela cerca e pelos padrões das cercas novas.</summary>
    public static StackPanel Appearance(Fence fence, Action changed, Func<IEnumerable<Fence>>? also = null, bool rows = false)
    {
        var panel = new StackPanel { Spacing = rows ? 4 : 12 };

        // Cada mudança vale para a cerca mostrada e, se houver, para as outras (só o que foi mexido).
        void Set(Action<Fence> apply)
        {
            apply(fence);
            foreach (var other in also?.Invoke() ?? []) apply(other);
        }

        T Add<T>(T control) where T : UIElement { panel.Children.Add(control); return control; }
        void Section(string text) => Add(new TextBlock { Text = text, FontSize = rows ? 14 : 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new(0, rows ? 24 : 12, 0, rows ? 4 : 0) });

        // Na janela de configurações: rótulo à esquerda e controle à direita, como os outros cartões.
        void Row(string header, FrameworkElement control)
        {
            var grid = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new(), new() { Width = GridLength.Auto } } };
            grid.Children.Add(new TextBlock { Text = header, FontSize = 14, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
            Add(new Border
            {
                Child = grid, Padding = new(16, 10, 12, 10), MinHeight = 56, CornerRadius = new(4), BorderThickness = new(1),
                Background = (Brush)Microsoft.UI.Xaml.Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
                BorderBrush = (Brush)Microsoft.UI.Xaml.Application.Current.Resources["CardStrokeColorDefaultBrush"],
            });
        }

        void Choice(string header, (string Text, object Value)[] options, object current, Action<object> set)
        {
            var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            if (rows) { box.MinWidth = 220; box.HorizontalAlignment = HorizontalAlignment.Right; Row(header, box); }
            else { box.Header = header; Add(box); }
            foreach (var (text, value) in options)
                box.Items.Add(new ComboBoxItem { Content = text, Tag = value, IsSelected = Equals(value, current) });
            box.SelectionChanged += (_, _) => { set(((ComboBoxItem)box.SelectedItem).Tag); changed(); };
        }

        void Range(string header, double min, double max, double step, double current, Action<double> set)
        {
            var slider = new Slider { Minimum = min, Maximum = max, StepFrequency = step, Value = current };
            if (rows) { slider.Width = 220; Row(header, slider); }
            else { slider.Header = header; Add(slider); }
            slider.ValueChanged += (_, e) => { set(e.NewValue); changed(); };
        }

        void Switch(string header, bool current, Action<bool> set)
        {
            var toggle = new ToggleSwitch { IsOn = current, OnContent = "", OffContent = "", MinWidth = 0 };
            if (rows) Row(header, toggle);
            else { toggle.Header = header; Add(toggle); }
            toggle.Toggled += (_, _) => { set(toggle.IsOn); changed(); };
        }

        void Colour(string header, string? current, Action<string?> set)
        {
            var picker = new ColorPicker { IsMoreButtonVisible = false, IsAlphaEnabled = false, IsColorChannelTextInputVisible = false };
            if (current is { Length: 7 } && uint.TryParse(current.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var v))
                picker.Color = Color.FromArgb(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v);
            picker.ColorChanged += (_, e) => { set($"#{e.NewColor.R:X2}{e.NewColor.G:X2}{e.NewColor.B:X2}"); changed(); };
            var reset = new Button { Content = "Usar a cor do tema" };
            reset.Click += (_, _) => { set(null); changed(); };
            Add(new Expander { Header = header, HorizontalAlignment = HorizontalAlignment.Stretch, Content = new StackPanel { Spacing = 8, Children = { picker, reset } } });
        }

        Section("Título");
        Choice("Mostrar título", [("Sempre", "always"), ("Ao passar o mouse", "hover"), ("Nunca", "hidden")], fence.TitleMode, v => Set(f => f.TitleMode = (string)v));
        Choice("Fonte do título", new[] { "Segoe UI Variable", "Segoe UI", "Bahnschrift", "Consolas", "Georgia" }.Select(f => (f, (object)f)).ToArray(), fence.Font, v => Set(f => f.Font = (string)v));
        Range("Tamanho da fonte", 10, 24, 1, fence.FontSize, v => Set(f => f.FontSize = v));
        Section("Tamanhos");
        Choice("Tamanho dos ícones", [("Pequeno", 32), ("Médio", 48), ("Grande", 64), ("Muito grande", 96)], fence.IconSize, v => Set(f => f.IconSize = (int)v));
        Range("Espaço entre ícones", 0, 32, 2, fence.Spacing, v => Set(f => f.Spacing = (int)v));
        Section("Cores");
        Choice("Tema da cerca (sem cor própria)", [("Automático (segue o Windows)", "auto"), ("Claro", "light"), ("Escuro", "dark")], fence.Theme, v => Set(f => f.Theme = (string)v));
        Colour("Cor de fundo", fence.Color, v => Set(f => f.Color = v));
        Colour("Cor do título", fence.TitleColor, v => Set(f => f.TitleColor = v));
        Range("Opacidade do fundo", 0.05, 1, 0.05, fence.Opacity, v => Set(f => f.Opacity = v));
        Section("Formato");
        Range("Arredondamento dos cantos", 0, 24, 1, fence.Radius, v => Set(f => f.Radius = (int)v));
        Section("Comportamento");
        Switch("Mostrar como lista", fence.ListMode, v => Set(f => f.ListMode = v));
        Switch("Abrir com um clique", fence.SingleClick, v => Set(f => f.SingleClick = v));
        Switch("Ocultar setas de atalho e selos do OneDrive", fence.HideOverlays, v => Set(f => f.HideOverlays = v));
        Section("Privacidade");
        Switch("Sempre privada", fence.AlwaysPrivate, v => Set(f => f.AlwaysPrivate = v));
        Choice("Revelar", [("Ao passar o mouse", "hover"), ("Com a Área de trabalho ativa", "desktop"), ("Nunca", "never")], fence.Reveal, v => Set(f => f.Reveal = (string)v));
        Switch("Ocultar o título", fence.MaskTitle, v => Set(f => f.MaskTitle = v));
        Switch("Ocultar os nomes", fence.MaskNames, v => Set(f => f.MaskNames = v));
        Switch("Desfocar os ícones", fence.MaskIcons, v => Set(f => f.MaskIcons = v));
        return panel;
    }
}
