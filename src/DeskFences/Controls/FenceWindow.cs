using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using DeskFences.Core;
using DeskFences.Interop;
using DeskFences.Models;
using DeskFences.Services;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;
using static DeskFences.Interop.Native;
using Layout = DeskFences.Core.Layout;

namespace DeskFences.Controls;

/// <summary>Uma janela de cerca; com abas, hospeda várias cercas/portais.</summary>
sealed class FenceWindow : Window
{
    sealed class Card : Grid
    {
        public void Cursor(InputSystemCursorShape shape) => ProtectedCursor = InputSystemCursor.Create(shape);
    }

    /// <summary>A cerca hospedeira: posição, tamanho e fundo da janela.</summary>
    public Fence Data { get; }
    /// <summary>A aba visível: itens e ícones.</summary>
    public Fence Tab { get; private set; }
    public nint Hwnd { get; }
    public IReadOnlyList<string> ShownKeys => items.Select(i => i.Key).ToList();

    readonly FenceManager manager;
    readonly Card root = new() { AllowDrop = true };
    readonly FontIcon badge = new() { FontSize = 28, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    const int MiniSide = 64;
    long lastPress;
    POINT lastPressAt;
    readonly Grid header = new() { Background = new SolidColorBrush(default) };
    readonly TextBlock title = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(32, 0, 32, 0) };
    readonly StackPanel tabs = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(6, 4, 34, 0), Spacing = 2 };
    readonly Button lens = new() { Content = new FontIcon { Glyph = "\uE721", FontSize = 12 }, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 6, 0), Padding = new(6), Background = new SolidColorBrush(default), BorderThickness = new(0), Opacity = 0 };
    readonly TextBox search = new() { PlaceholderText = "Filtrar...", Margin = new(8, 0, 8, 6), Visibility = Visibility.Collapsed };
    readonly Border backdrop = new() { Visibility = Visibility.Collapsed };
    readonly Grid tile = new() { Visibility = Visibility.Collapsed };
    readonly GridView grid = new() { SelectionMode = ListViewSelectionMode.Extended, Padding = new(6, 0, 6, 6) };

    IReadOnlyList<DesktopItem> items = [];
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IconPixels, WriteableBitmap> bitmaps = [];
    string shown = "";
    double rasterization;
    bool hovered, selected, dragSource;
    int edges, height;
    POINT dragFrom;
    Box dragStart, rowStart;
    Box? rowTo;
    static readonly HashSet<Microsoft.UI.Dispatching.DispatcherQueueTimer> timers = [];
    static long rowDragEnd; // quando a linha foi solta
    static bool rowDrag; // a linha de botões está sendo arrastada
    List<(FenceWindow Fence, Box Start)>? dragging;
    EventHandler<object>? animation;

    public FenceWindow(FenceManager manager, Fence data)
    {
        (this.manager, Data) = (manager, data);
        Tab = manager.Members(data).FirstOrDefault(f => f.Id == data.ActiveTab) ?? data;

        header.Children.Add(title);
        header.Children.Add(tabs);
        header.Children.Add(lens);
        for (var i = 0; i < 3; i++) root.RowDefinitions.Add(new RowDefinition { Height = i < 2 ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(search, 1);
        Grid.SetRow(grid, 2);
        root.Children.Add(header);
        root.Children.Add(search);
        root.Children.Add(grid);
        // Fundo da cerca aberta a partir de um botão: fica fora da faixa do botão, que continua à vista.
        Grid.SetRowSpan(backdrop, 3);
        root.Children.Insert(0, backdrop);
        Grid.SetRowSpan(tile, 3);
        tile.Children.Add(badge);
        root.Children.Add(tile);

        var container = new Style(typeof(GridViewItem));
        container.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 0.0));
        container.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 0.0));
        container.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0)));
        grid.ItemContainerStyle = container;
        grid.ItemContainerTransitions = new TransitionCollection(); // sem os ícones deslizarem a cada abertura
        // Modelo + ContainerContentChanging: portais grandes só criam o que está na tela.
        grid.ItemTemplate = (DataTemplate)XamlReader.Load("<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><StackPanel Spacing='4' Background='Transparent'/></DataTemplate>");
        grid.ContainerContentChanging += OnContent;
        Content = root;

        ((OverlappedPresenter)AppWindow.Presenter).SetBorderAndTitleBar(false, false);
        AppWindow.IsShownInSwitchers = false;
        Hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        FenceHost.Prepare(Hwnd);
        SystemBackdrop = new TransparentBackdrop();

        header.RightTapped += (_, e) => { e.Handled = true; manager.ShowFenceMenu(this); };
        lens.Click += (_, _) => { if (search.Visibility == Visibility.Visible) CloseSearch(); else OpenSearch(); };
        search.TextChanged += (_, _) => Filter();
        search.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Escape) CloseSearch(); };
        root.PointerPressed += OnPressed;
        root.PointerMoved += OnMoved;
        root.PointerReleased += (_, e) => { root.ReleasePointerCapture(e.Pointer); EndDrag(); };
        root.PointerCaptureLost += (_, _) => EndDrag();
        root.PointerEntered += (_, _) => WantHover();
        // O arraste de um item também dispara a saída. No botão, só fecha se o mouse saiu mesmo: uma dica ou menu por cima também dispara a saída.
        root.PointerExited += (_, _) => { dwell?.Stop(); if (dragging is not null || dragSource) return; if (IsButton) CloseIfOutside(); else Hover(false); };
        root.ActualThemeChanged += (_, _) => ApplyColors();
        // Arrastar um ícone sobre o botão também o abre.
        // O botão não abre com o item em cima: passando por vários, as caixas abriam todas, uma sobre a outra. Basta soltar no botão.
        root.DragOver += (_, e) => OnDragOver(e, Tab);
        root.DragLeave += (_, _) => { if (IsButton) CloseIfOutside(); }; // passar de um ícone para outro também dispara
        root.Drop += (_, e) => OnDrop(e, Tab);
        // Outro monitor ou outra escala: refaz cabeçalho e ícones no tamanho certo.
        root.Loaded += (_, _) =>
        {
            rasterization = root.XamlRoot.RasterizationScale;
            root.XamlRoot.Changed += (x, _) =>
            {
                if (x.RasterizationScale == rasterization) return;
                rasterization = x.RasterizationScale;
                ApplyStyle();
            };
            // O estilo inicial usou o DPI do monitor onde a janela nasceu, não o de destino.
            ApplyStyle();
            Reposition();
            FenceHost.Repaint(Hwnd);
        };
        grid.RightTapped += (_, e) => e.Handled = true;
        Closed += (_, _) => { StopAnimation(); guard?.Stop(); dwell?.Stop(); };

        height = TargetHeight();
        ApplyStyle();
        var box = Place();
        DesktopShell.Anchor(Hwnd, box.X, box.Y, box.W, box.H);
    }

    double Scale => GetDpiForWindow(Hwnd) / 96.0;
    // Na linha, o cabeçalho da cerca aberta cobre a faixa dos botões: passar por ele troca de cerca sem tocar nos itens.
    bool InRow => IsButton && manager.Settings.IconRow;
    public bool IsButton => manager.IsButton(Data);
    int HeaderHeight => (int)((IsButton && Strip == 2 ? MiniSide + 40 : Math.Max(32, Data.FontSize + 18)) * Scale);
    // Pelo modelo, não pela lista de janelas: o construtor roda antes de a janela entrar nela.
    List<Fence> Hosts => manager.Settings.Fences.Where(f => f.TabOf is null && manager.IsButton(f)).ToList();
    int Side => (int)(MiniSide * Scale);
    int Gap => (int)(4 * Scale);
    Box RowStart => manager.RowOrigin(Hosts.Count * (Side + Gap) - Gap, Side);
    Box RowSlot(int index) => Layout.RowSlot(RowStart, index, Side, Gap, manager.Settings.RowVertical);
    Box AreaOf(Box slot) => FenceManager.Areas().FirstOrDefault(a => a.Intersects(slot), FenceManager.Areas()[0]);
    // De que lado da cerca aberta ficam os botões da linha (só depende do botão, não do tamanho dela).
    /// <summary>Onde está o botão desta cerca: o lugar na linha, ou a posição própria quando solto.</summary>
    Box Slot => InRow ? RowSlot(Hosts.IndexOf(Data)) : manager.Visible(new(Data.X, Data.Y, Side, Side));
    bool Vertical => InRow && manager.Settings.RowVertical;
    int Strip
    {
        get
        {
            var slot = Slot;
            return Layout.RowPanel(slot, AreaOf(slot), Side, Side, Vertical).Strip;
        }
    }
    // Faixa vazia em DIPs sobre os botões; em cima quem faz esse papel é o cabeçalho.
    Thickness RowPadding()
    {
        const int pad = MiniSide + 8;
        return !IsButton ? default : Strip switch { 1 => new(pad, 0, 0, 0), 4 => new(0, 0, pad, 0), 8 => new(0, 0, 0, pad), _ => default };
    }
    // Botão e cerca aberta têm a mesma origem; origens diferentes fariam a cerca abrir e fechar sem parar.
    Box Place()
    {
        if (!IsButton) return manager.Visible(new(Data.X, Data.Y, TargetWidth(), TargetHeight()));
        // A janela do botão tem sempre o tamanho e o lugar da caixa aberta: só a região visível (Clip) muda ao passar o mouse.
        // Crescer a janela para cima (linha embaixo) mudava a origem dela e o Windows mostrava por alguns quadros desenhos fora do lugar.
        var slot = Slot;
        return Layout.RowPanel(slot, AreaOf(slot), TargetWidth(), TargetHeight(), Vertical).Window;
    }
    bool Mini => IsButton && !hovered && search.Visibility != Visibility.Visible;
    int TargetWidth() => Data.Width + (int)((RowPadding().Left + RowPadding().Right) * Scale);
    int TargetHeight() => (Data.RolledUp && !IsButton && !hovered ? HeaderHeight : FullHeight()) + (int)(RowPadding().Bottom * Scale);

    (int L, int T, int R, int B) clip, band;
    // Lado em que a caixa abre (em cima/embaixo e, na linha horizontal, para a direita ou para a esquerda do botão).
    int Edge => Strip * 2 + (!Vertical && Place().X < Slot.X ? 1 : 0);
    int stripAt; // de que lado a caixa abria quando a janela foi posta pela última vez
    Box slotAt; // onde estava o botão quando a janela foi posta pela última vez
    /// <summary>Botão fechado: só o quadrado dele aparece e recebe o mouse. Aberto: a janela inteira.</summary>
    void Clip(Box? known = null)
    {
        if (!IsButton)
        {
            // Voltou a ser caixa: sem isto a região recortada do botão ficava e só aparecia o quadradinho.
            if (clip != default) { (clip, band) = (default, default); SetWindowRgn(Hwnd, 0, true); }
            return;
        }
        GetWindowRect(Hwnd, out var w);
        var s = known ?? Slot;
        var (width, height) = (w.Right - w.Left, w.Bottom - w.Top);
        var slot = (s.X - w.Left, s.Y - w.Top, s.Right - w.Left, s.Bottom - w.Top);
        var now = Mini ? slot : (0, 0, width, height);
        // Aberta, a janela cobriria também os botões vizinhos da linha: soltar um item neles caía na própria cerca.
        var strip = Mini ? default : Strip switch
        {
            2 => (0, 0, width, slot.Item4),
            8 => (0, slot.Item2, width, height),
            1 => (0, 0, slot.Item3, height),
            4 => (slot.Item1, 0, width, height),
            _ => default,
        };
        if (now == clip && strip == band) return;
        (clip, band) = (now, strip);
        var region = CreateRectRgn(now.Item1, now.Item2, now.Item3, now.Item4);
        if (strip != default)
        {
            var hole = CreateRectRgn(strip.Item1, strip.Item2, strip.Item3, strip.Item4);
            var own = CreateRectRgn(slot.Item1, slot.Item2, slot.Item3, slot.Item4);
            CombineRgn(hole, hole, own, 4); // RGN_DIFF: a faixa sem o próprio botão
            CombineRgn(region, region, hole, 4);
            DeleteObject(hole);
            DeleteObject(own);
        }
        SetWindowRgn(Hwnd, region, true); // o sistema passa a ser dono da região
    }
    int FullHeight() => !manager.Settings.AutoSize ? Data.Height
        : HeaderHeight + (int)((Layout.ContentHeight(items.Count, Data.Width / Scale, Tab.IconSize, Tab.Spacing, Tab.ListMode) + (search.Visibility == Visibility.Visible ? 40 : 0)) * Scale);

    void ApplyMode()
    {
        var mini = Mini;
        badge.Visibility = tile.Visibility = IsButton ? Visibility.Visible : Visibility.Collapsed;
        backdrop.Visibility = IsButton && !mini ? Visibility.Visible : Visibility.Collapsed;
        header.Visibility = grid.Visibility = mini ? Visibility.Collapsed : Visibility.Visible;
        badge.Glyph = Glyph(Data);
        // Botão com tamanho fixo: o empurrão de 1 px do Repaint redesenha sem mexer no desenho.
        root.Width = root.Height = mini ? MiniSide : double.NaN;
        // Fechado, o botão fica onde está o lugar dele dentro da janela grande (a mesma da caixa aberta).
        MiniOffset();
        (root.HorizontalAlignment, root.VerticalAlignment) = mini
            ? (HorizontalAlignment.Left, VerticalAlignment.Top)
            : (HorizontalAlignment.Stretch, VerticalAlignment.Stretch);
        // Na linha os botões ficam por cima do alto da cerca: nome, abas e lupa descem para baixo deles.
        var under = IsButton && Strip == 2;
        title.VerticalAlignment = lens.VerticalAlignment = under ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        tabs.VerticalAlignment = under ? VerticalAlignment.Bottom : VerticalAlignment.Stretch;
        title.Margin = new(32, 0, 32, under ? 8 : 0);
        lens.Margin = new(0, 0, 6, under ? 8 : 0); // a faixa do cabeçalho dentro da caixa tem 36 px: nome e lupa ficam no meio dela
        // Margem em cada parte, não Padding na raiz: com Padding o XAML recortava o botão desenhado na faixa.
        var pad = mini ? default : RowPadding();
        // Nome, abas e lupa se afastam da curva dos cantos (nos estilos Vidro e Círculo ela é bem maior que o Arredondamento).
        var corner = IsButton ? manager.Settings.IconStyle switch { "glass" => 20, "circle" => 28, _ => Data.Radius } : Data.Radius;
        var inset = corner * 0.6;
        header.Margin = pad with { Top = 0, Bottom = 0, Left = pad.Left + inset, Right = pad.Right + inset };
        search.Margin = pad with { Top = 0, Bottom = 0, Left = pad.Left + inset + 4, Right = pad.Right + inset + 4 };
        grid.Margin = pad with { Top = 0 };
        backdrop.Margin = under && !mini ? new(0, MiniSide + 4, 0, 0) : pad;
        if (mini || !IsButton)
        {
            (tile.Width, tile.Height, tile.Margin) = (double.NaN, double.NaN, default);
            (tile.HorizontalAlignment, tile.VerticalAlignment) = (HorizontalAlignment.Stretch, VerticalAlignment.Stretch);
        }
        else
        {
            // O botão continua exatamente onde estava, mesmo com a janela empurrada para caber na tela.
            var (slot, window) = (Slot, Place());
            (tile.Width, tile.Height) = (MiniSide, MiniSide);
            (tile.HorizontalAlignment, tile.VerticalAlignment) = (HorizontalAlignment.Left, VerticalAlignment.Top);
            tile.Margin = new((slot.X - window.X) / Scale, (slot.Y - window.Y) / Scale, 0, 0);
        }
        ApplyColors(); // o estilo do botão vale só enquanto ele é botão
        // Só no botão que abre com clique: abrindo ao passar o mouse, a dica aparecia por cima da caixa e fazia a caixa fechar e abrir (o nome já está no cabeçalho dela).
        ToolTipService.SetToolTip(badge, manager.Settings.IconClick && !(Private(Data) && Data.MaskTitle) ? Data.Title : null);
    }

    static string Glyph(Fence fence) => fence.Icon ?? fence.Kind switch
    {
        "games" => "\uE7FC", "stores" => "\uE719", "utilities" => "\uE713", "web" => "\uE774",
        "media" => "\uE714", "folders" => "\uE8B7", "files" => "\uE82D", _ => "\uE71D",
    };
    bool Private(Fence fence) => (manager.Settings.Privacy || fence.AlwaysPrivate) && fence.Reveal switch
    {
        "never" => true,
        "desktop" => !(manager.DesktopActive || manager.Peeking), // no Peek a cerca está à mostra sobre outros programas
        _ => !hovered,
    };

    // No botão a cerca só fica aberta sob o mouse: revelar a cerca toda nunca esconderia nada, então revela só o item apontado.
    bool Masked(Fence fence, string? key = null) =>
        Private(fence) || (IsButton && fence.Reveal == "hover" && (manager.Settings.Privacy || fence.AlwaysPrivate) && (key is null || key != pointed));
    string? pointed;

    bool AnyReveals(string reveal) => manager.Members(Data).Any(f => (manager.Settings.Privacy || f.AlwaysPrivate) && f.Reveal == reveal);

    public void DesktopChanged()
    {
        if (!AnyReveals("desktop")) return;
        BuildHeader();
        LoadItems();
    }

    /// <summary>O que se vê da cerca: botão fechado é só o quadrado dele, o resto da janela é recortado.</summary>
    public Box Frame
    {
        get
        {
            if (IsButton && Mini) return Slot;
            GetWindowRect(Hwnd, out var r);
            return new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        }
    }

    public bool HeaderContains(POINT p)
    {
        var f = Frame;
        return IsWindowVisible(Hwnd) && p.X >= f.X && p.X < f.Right && p.Y >= f.Y && p.Y < f.Y + HeaderHeight;
    }

    public bool Selected
    {
        get => selected;
        set { if (selected == value) return; selected = value; ApplyColors(); } // o laço chama a cada movimento do mouse
    }

    // ---------- aparência ----------

    /// <summary>Largura da cerca (px) que dá exatamente essas colunas (a conta de Layout.ContentHeight, com folga).</summary>
    public int WidthFor(Fence fence, int columns) => (int)Math.Ceiling((columns * (fence.IconSize + 34 + fence.Spacing) + 20) * Scale);

    void ApplyColumns()
    {
        if (!Tab.ListMode && Tab.Columns > 0) Data.Width = WidthFor(Tab, Tab.Columns);
    }

    public void ApplyStyle()
    {
        ApplyColumns();
        title.FontFamily = new FontFamily(Data.Font);
        title.FontSize = Data.FontSize;
        header.Height = HeaderHeight / Scale;
        root.CornerRadius = new CornerRadius(Data.Radius);
        BuildHeader();
        ApplyColors();
        ApplyTitle();
        LoadItems();
        Reposition();
    }

    void BuildHeader()
    {
        var members = manager.Members(Data);
        if (!members.Contains(Tab)) Tab = Data;
        title.Text = Private(Tab) && Tab.MaskTitle ? "••••••" : Tab.Title;
        title.Visibility = members.Count > 1 ? Visibility.Collapsed : Visibility.Visible;
        tabs.Children.Clear();
        if (members.Count < 2) return;
        foreach (var fence in members)
        {
            var own = Parse(fence.Color);
            var tab = new Border
            {
                Padding = new(10, 3, 10, 3), CornerRadius = new(4, 4, 0, 0),
                Background = new SolidColorBrush(own is { } o
                    ? Color.FromArgb((byte)(fence == Tab ? 220 : 90), o.R, o.G, o.B)
                    : Color.FromArgb((byte)(fence == Tab ? 60 : 1), 128, 128, 128)),
                BorderThickness = new(0, 0, 0, 2), AllowDrop = true,
                BorderBrush = new SolidColorBrush(fence == Tab ? (Color)Application.Current.Resources["SystemAccentColor"] : default),
                Child = new TextBlock { Text = Private(fence) && fence.MaskTitle ? "••••" : fence.Title, FontFamily = new FontFamily(Data.Font), FontSize = Data.FontSize - 1, MaxWidth = 140, TextTrimming = TextTrimming.CharacterEllipsis },
            };
            // Na aba ativa a cor própria é quase opaca: o texto acompanha a luminosidade dela.
            if (own is { } chip && fence == Tab) ((TextBlock)tab.Child).Foreground = new SolidColorBrush(IsLight(chip) ? Color.FromArgb(255, 0, 0, 0) : Color.FromArgb(255, 255, 255, 255));
            var target = fence;
            // Soltar sobre uma aba entrega à cerca dela, mesmo sem estar visível.
            tab.DragOver += (_, e) => { e.Handled = true; OnDragOver(e, target); };
            tab.Drop += (_, e) => { e.Handled = true; OnDrop(e, target); };
            // Clique troca de aba; arrastar para fora da janela separa.
            tab.PointerPressed += (s, e) =>
            {
                if (!e.GetCurrentPoint(tab).Properties.IsLeftButtonPressed) return;
                ((UIElement)s).CapturePointer(e.Pointer);
                e.Handled = true;
            };
            tab.PointerReleased += (s, e) =>
            {
                if (e.GetCurrentPoint(tab).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased) return;
                ((UIElement)s).ReleasePointerCapture(e.Pointer);
                e.Handled = true;
                GetCursorPos(out var p);
                var f = Frame;
                if (p.X < f.X || p.X > f.Right || p.Y < f.Y || p.Y > f.Bottom)
                {
                    if (target != Data) manager.Detach(target, p.X - 40, p.Y - 10);
                    return;
                }
                if (DoubleClicked()) { RollUpByClick(); return; }
                Tab = target;
                Data.ActiveTab = target.Id;
                CloseSearch();
                ApplyColumns();
                BuildHeader();
                LoadItems();
                Reposition();
                manager.Save();
            };
            tab.RightTapped += (_, e) =>
            {
                e.Handled = true;
                Tab = target;
                BuildHeader();
                LoadItems();
                DispatcherQueue.TryEnqueue(() => manager.ShowFenceMenu(this));
            };
            tabs.Children.Add(tab);
        }
    }

    static Color? Parse(string? hex) =>
        hex is { Length: 7 } && uint.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var v)
            ? Color.FromArgb(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v) : null;

    static bool IsLight(Color c) => c.R * 299 + c.G * 587 + c.B * 114 > 140_000;

    public void ApplyColors()
    {
        var custom = Parse(Data.Color);
        // Com cor própria, o texto acompanha a luminosidade dela; sem cor, vale o tema da cerca.
        var theme = custom is { } c ? (IsLight(c) ? ElementTheme.Light : ElementTheme.Dark)
            : Data.Theme switch { "light" => ElementTheme.Light, "dark" => ElementTheme.Dark, _ => ElementTheme.Default };
        if (IsButton && !Mini && ButtonStyle.PanelTheme(manager.Settings.IconStyle) is { } forced && custom is null && Data.Theme == "auto") theme = forced;
        root.RequestedTheme = theme;
        var color = custom ?? ((theme == ElementTheme.Default ? root.ActualTheme : theme) == ElementTheme.Light ? Color.FromArgb(255, 243, 243, 243) : Color.FromArgb(255, 32, 32, 32));
        color.A = (byte)(Math.Clamp(Data.Opacity, 0.05, 1) * 255); // nunca 0: não receberia cliques
        if (Parse(Data.TitleColor) is { } t) title.Foreground = new SolidColorBrush(t);
        else title.ClearValue(TextBlock.ForegroundProperty);
        var accent = (Color)Application.Current.Resources["SystemAccentColor"];
        var fill = new SolidColorBrush(color);
        var line = new SolidColorBrush(selected ? accent : Color.FromArgb(40, 128, 128, 128));
        var thickness = new Thickness(selected ? 2 : 1);
        var radius = new CornerRadius(Data.Radius);
        // Aberta a partir do botão, a janela é quase transparente (alfa 1 ainda recebe o mouse): o fundo é o backdrop.
        var open = IsButton && !Mini;
        root.Background = open ? new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) : fill;
        root.BorderThickness = open ? default : thickness;
        root.BorderBrush = line;
        root.CornerRadius = open ? default : radius;
        (backdrop.Background, backdrop.BorderBrush, backdrop.BorderThickness, backdrop.CornerRadius) = (fill, line, thickness, radius);
        (tile.Background, tile.BorderBrush, tile.BorderThickness, tile.CornerRadius) = (open ? fill : null, line, open ? thickness : default, radius);
        if (IsButton) ButtonStyle.Apply(open ? tile : root, badge, manager.Settings.IconStyle, manager.Settings.IconColor, Hosts.IndexOf(Data));
        if (open) ButtonStyle.ApplyPanel(backdrop, manager.Settings.IconStyle, manager.Settings.IconColor, Hosts.IndexOf(Data), color.A, custom is not null || (Data.Theme != "auto" && ButtonStyle.PanelTheme(manager.Settings.IconStyle) is { } own && own != theme));
        var faded = Math.Clamp(manager.Settings.IconOpacity, 0.2, 1);
        root.Opacity = IsButton && !open ? faded : 1;
        tile.Opacity = open ? faded : 1;
    }

    /// <summary>Confere o botão fechado: onde ele aparece na tela (janela + margem) tem que ser o lugar dele. Corrige se estiver fora e anota (deskfences-botoes.log na pasta temporária).</summary>
    public void Realign()
    {
        if (!IsButton || !Mini || rowDrag) return;
        var (slot, box) = (Slot, Place());
        GetWindowRect(Hwnd, out var r);
        var now = new Box(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        // Janela e margem podem ser outras (o arrasto mantém a distância): o que importa é onde o botão aparece.
        var (shownX, shownY) = (now.X + root.Margin.Left * Scale, now.Y + root.Margin.Top * Scale);
        if (Math.Abs(shownX - slot.X) <= 1.5 && Math.Abs(shownY - slot.Y) <= 1.5)
        {
            // Posição certa: só reaplica o recorte, que apaga qualquer cópia velha do botão que tenha ficado na área escondida.
            (clip, band) = (default, default);
            Clip();
            return;
        }
        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "deskfences-botoes.log"), $"{DateTime.Now:HH:mm:ss} {Data.Id} botão aparece em {shownX:F0},{shownY:F0} e devia estar em {slot.X},{slot.Y}; janela {now} margem {root.Margin.Left:F1},{root.Margin.Top:F1}\n"); } catch { }
        SetWindowPos(Hwnd, 0, box.X, box.Y, box.W, box.H, 0x114);
        root.Margin = new Thickness((slot.X - box.X) / Scale, (slot.Y - box.Y) / Scale, 0, 0);
        (clip, band) = (default, default);
        Clip();
    }

    /// <summary>Abre o botão que está sob o ponto (modo de abrir ao passar o mouse).</summary>
    public void HoverAt(int x, int y)
    {
        if (!IsButton || hovered || manager.Settings.IconClick) return;
        var f = Frame;
        if (x >= f.X && x < f.Right && y >= f.Y && y < f.Bottom) Hover(true);
    }

    void ApplyTitle()
    {
        var show = Data.TitleMode switch { "hidden" => false, "hover" => hovered, _ => true };
        title.Opacity = tabs.Opacity = show ? 1 : 0;
        lens.Opacity = hovered || search.Visibility == Visibility.Visible ? 1 : 0;
    }

    /// <summary>Animação do ícone quando o mouse o pega e a caixa abre, conforme a escolha: brilho (opacidade), pulinho (tamanho) ou os dois. Só mexe no desenho do ícone; ao fim tudo volta ao valor do estilo.</summary>
    static readonly (int Ms, double Value)[] Shake = [(0, 0.88), (40, 1.0), (75, 0.93), (110, 1.0), (140, 0.97), (170, 1.0)];
    static readonly (int Ms, double Value)[] SoftShake = [(0, 0.97), (80, 1.0), (150, 0.985), (220, 1.0)]; // caixa grande: tremer pouco, 3% já se vê

    /// <summary>Animação ao abrir a caixa: uma escolha para os botões (quadrado e desenho juntos) e outra para a cerca (fundo e contorno da caixa). Os itens e o cabeçalho nunca animam. Nada passa do tamanho normal. Valem mesmo com as animações do Windows desligadas.</summary>
    void PopIcon()
    {
        var (buttons, fence) = (manager.Settings.ButtonAnimation, manager.Settings.FenceAnimation);
        if (!IsButton || (buttons is "off" or null && fence is "off" or null)) return;
        var story = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        void Add(object target, string property, (int Ms, double Value)[] frames)
        {
            var steps = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimationUsingKeyFrames { FillBehavior = Microsoft.UI.Xaml.Media.Animation.FillBehavior.Stop };
            foreach (var (ms, value) in frames)
                steps.KeyFrames.Add(new Microsoft.UI.Xaml.Media.Animation.EasingDoubleKeyFrame
                {
                    KeyTime = TimeSpan.FromMilliseconds(ms),
                    Value = value,
                    EasingFunction = new Microsoft.UI.Xaml.Media.Animation.CubicEase { EasingMode = Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseOut },
                });
            Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(steps, (DependencyObject)target);
            Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(steps, property);
            story.Children.Add(steps);
        }
        void Shaking(FrameworkElement e, (int Ms, double Value)[] frames)
        {
            e.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
            var scale = e.RenderTransform as Microsoft.UI.Xaml.Media.ScaleTransform ?? (Microsoft.UI.Xaml.Media.ScaleTransform)(e.RenderTransform = new Microsoft.UI.Xaml.Media.ScaleTransform());
            Add(scale, "ScaleX", frames);
            Add(scale, "ScaleY", frames);
        }
        if (buttons is "glow" or "both") { Add(tile, "Opacity", [(0, 0.8), (130, 1.0)]); Add(badge, "Opacity", [(0, 0.7), (150, 1.0)]); } // o brilho caía para ~30%: passando rápido, vários botões ficavam escuros ao mesmo tempo
        if (buttons is "pop" or "both") { Shaking(tile, Shake); Shaking(badge, Shake); }
        if (fence is "glow" or "both") Add(backdrop, "Opacity", [(0, 0), (220, 1.0)]);
        if (fence is "pop" or "both") Shaking(backdrop, SoftShake);
        story.Begin();
    }

    void Hover(bool value)
    {
        if (hovered == value) return;
        hovered = value;
        ApplyTitle();
        if (IsButton)
        {
            // Rede de segurança: com o mouse rápido o Windows às vezes não avisa a saída e a caixa ficava aberta. O relógio só roda com a caixa aberta.
            if (value)
            {
                manager.CloseOthers(this); // com o mouse rápido a saída do outro às vezes não chega: sem isto várias caixas ficavam abertas juntas
                guard ??= DispatcherQueue.CreateTimer();
                guard.Interval = TimeSpan.FromMilliseconds(60);
                guard.Tick -= GuardTick;
                guard.Tick += GuardTick;
                guard.Start();
            }
            else guard?.Stop();
            // Fora do evento do ponteiro: redimensionar dentro dele derrubava o XAML.
            // Entra-sai-entra rápido enfileirava um pedido por troca; um só basta, ele lê o estado do momento.
            if (applying) return;
            applying = true;
            DispatcherQueue.TryEnqueue(() =>
            {
                applying = false;
                Reposition();
                if (hovered) PopIcon();
                if (hovered) manager.LowerOthers(this); // as cercas nunca sobem: as outras descem
                else _ = RepaintClosed(); // ao voltar a ser botão também pode ficar vazio
            });
        }
        else if (Data.RolledUp && search.Visibility != Visibility.Visible) SetHeight(TargetHeight(), animate: true);
        // Fechar com o mouse sobre um item não dispara a saída dele: sem isto ficaria revelado na próxima abertura.
        if (!value && pointed is not null) (pointed, shown) = (null, "");
        if (AnyReveals("hover")) { BuildHeader(); LoadItems(); }
    }

    Microsoft.UI.Dispatching.DispatcherQueueTimer? guard, dwell;
    bool applying;

    /// <summary>
    /// O mouse chegou: o botão só abre se ele ficar uns 40 ms. Numa passada rápida pela linha nenhum abre nem anima
    /// (antes todos piscavam e a CPU ia a quase um núcleo). Chamado também ao mover, porque o aviso de entrada se perde
    /// quando a janela muda de tamanho sob o mouse (a caixa reabria só depois de ~1 s).
    /// </summary>
    void WantHover()
    {
        // Arrastando a linha, o mouse rápido encostava em outro botão e o abria por um instante.
        if (hovered || (IsButton && manager.Settings.IconClick) || rowDrag || Environment.TickCount64 - rowDragEnd <= 300) return;
        if (!IsButton) { Hover(true); return; }
        if (dwell is null)
        {
            dwell = DispatcherQueue.CreateTimer();
            dwell.Interval = TimeSpan.FromMilliseconds(40);
            dwell.IsRepeating = false;
            dwell.Tick += (_, _) => { GetCursorPos(out var p); HoverAt(p.X, p.Y); };
        }
        if (!dwell.IsRunning) dwell.Start();
    }

    /// <summary>Outro botão abriu: este fecha já (menos a cerca de onde sai um arraste).</summary>
    public void ForceClose()
    {
        if (IsButton && hovered && !dragSource && dragging is null) Hover(false);
    }
    void GuardTick(Microsoft.UI.Dispatching.DispatcherQueueTimer t, object _)
    {
        if (!hovered || !IsButton) { t.Stop(); return; }
        CloseIfOutside();
    }

    // O empurrão de 1 px só serve ao botão fechado: com a cerca aberta de novo ele a faria tremer (passar por vários botões enfileirava vários).
    // Com o mouse parado sobre o botão, o empurrão dispara entrar/sair do ponteiro, que agenda outro empurrão: a tremida não parava. Só empurra com o mouse fora.
    async Task RepaintClosed()
    {
        // Duas vezes: passando rápido, o primeiro empurrão pode cair antes de o XAML terminar de fechar e o botão fica vazio.
        foreach (var wait in new[] { 300, 1500 })
        {
            await Task.Delay(wait);
            GetCursorPos(out var p);
            var f = Frame;
            if (!hovered && !(p.X >= f.X && p.X < f.Right && p.Y >= f.Y && p.Y < f.Bottom)) FenceHost.Repaint(Hwnd, () => !hovered, 0);
        }
    }

    /// <summary>Fecha o que ficou aberto longe do mouse. A cerca de onde sai o arraste fica aberta até soltar.</summary>
    public void CloseIfOutside()
    {
        if (dragSource || dragging is not null || !hovered) return;
        GetCursorPos(out var p);
        var f = Frame;
        if (p.X < f.X || p.X >= f.Right || p.Y < f.Y || p.Y >= f.Bottom) { Hover(false); return; }
        // Na faixa dos botões vizinhos (fora da região da janela) o mouse já é do outro botão: esta caixa fecha.
        GetWindowRect(Hwnd, out var w);
        var (x, y) = (p.X - w.Left, p.Y - w.Top);
        var s = Slot;
        var inBand = band != default && x >= band.L && x < band.R && y >= band.T && y < band.B;
        var inSlot = p.X >= s.X && p.X < s.Right && p.Y >= s.Y && p.Y < s.Bottom;
        if (inBand && !inSlot) Hover(false);
    }

    bool DoubleClicked()
    {
        GetCursorPos(out var p);
        var now = Environment.TickCount64;
        var twice = now - lastPress <= GetDoubleClickTime() && Math.Abs(p.X - lastPressAt.X) + Math.Abs(p.Y - lastPressAt.Y) <= 8;
        (lastPress, lastPressAt) = (twice ? 0 : now, p);
        return twice;
    }

    void RollUpByClick()
    {
        if (!manager.Settings.DoubleClickRollUp || IsButton) return;
        ToggleRollUp();
        manager.Save();
    }

    public void ToggleRollUp()
    {
        Data.RolledUp = !Data.RolledUp;
        hovered = false;
        SetHeight(TargetHeight(), animate: true);
    }

    static readonly Windows.UI.ViewManagement.UISettings ui = new();
    static bool Animations => ui.AnimationsEnabled; // segue o Windows

    void StopAnimation()
    {
        if (animation is null) return;
        CompositionTarget.Rendering -= animation;
        animation = null;
    }

    // O evento Rendering só fica ligado durante a animação: nada roda em repouso.
    void SetHeight(int target, bool animate)
    {
        StopAnimation();
        var from = height;
        height = target;
        if (!animate || !Animations || from == target)
        {
            SetWindowPos(Hwnd, 0, 0, 0, Frame.W, target, 0x16); // NOMOVE | NOZORDER | NOACTIVATE
            return;
        }
        var clock = System.Diagnostics.Stopwatch.StartNew(); // TickCount anda em saltos de 16 ms: engasgava
        animation = (_, _) =>
        {
            var t = Math.Min(1, clock.Elapsed.TotalMilliseconds / 140);
            SetWindowPos(Hwnd, 0, 0, 0, Frame.W, from + (int)((target - from) * (1 - (1 - t) * (1 - t))), 0x16);
            if (t >= 1) StopAnimation();
        };
        CompositionTarget.Rendering += animation;
    }

    // ---------- busca ----------

    // A cerca não recebe teclado; durante a busca ela pode ser ativada.
    void OpenSearch()
    {
        SetWindowLongPtr(Hwnd, GWL_EXSTYLE, GetWindowLongPtr(Hwnd, GWL_EXSTYLE) & ~WS_EX_NOACTIVATE);
        search.Visibility = Visibility.Visible;
        SetForegroundWindow(Hwnd);
        DispatcherQueue.TryEnqueue(() => search.Focus(FocusState.Programmatic));
        if (manager.Settings.AutoSize) Reposition();
    }

    void CloseSearch()
    {
        if (search.Visibility != Visibility.Visible) return;
        search.Visibility = Visibility.Collapsed;
        search.Text = "";
        Filter(); // o TextChanged não dispara com o campo já recolhido
        SetWindowLongPtr(Hwnd, GWL_EXSTYLE, GetWindowLongPtr(Hwnd, GWL_EXSTYLE) | WS_EX_NOACTIVATE);
        ApplyTitle();
        if (manager.Settings.AutoSize || IsButton) Reposition();
    }

    void Filter() => grid.ItemsSource = search.Text.Length == 0
        ? items
        : items.Where(i => i.Name.Contains(search.Text, StringComparison.CurrentCultureIgnoreCase)).ToList();

    // ---------- itens ----------

    public void LoadItems()
    {
        var list = manager.ItemsOf(Tab);
        var state = $"{Tab.Id}|{Tab.IconSize}|{Tab.Spacing}|{Tab.HideOverlays}|{Masked(Tab) && Tab.MaskNames}{Masked(Tab) && Tab.MaskIcons}{manager.Settings.PrivacyStyle}|{Scale}|{(Tab.ListMode ? Data.Width : 0)}|" + string.Join('|', list.Select(i => i.Key + i.Name));
        if (state == shown) return;
        shown = state;
        items = list;
        grid.ItemsSource = null; // força recriar quando só o estilo mudou
        Filter();
        if (manager.Settings.AutoSize && dragging is null) Reposition();
    }

    void OnContent(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.ItemContainer.ContentTemplateRoot is not StackPanel panel) return;
        args.Handled = true;
        if (args.InRecycleQueue)
        {
            panel.Children.Clear();
            return;
        }
        var item = (DesktopItem)args.Item;
        if (panel.Children.Count == 0 && panel.Tag is null) Hook(panel);
        panel.Tag = item.Key;
        Fill(panel, item);
    }

    void Fill(StackPanel panel, DesktopItem item)
    {
        panel.Children.Clear();

        var list = Tab.ListMode;
        var size = list ? 20 : Tab.IconSize;
        var hideName = Masked(Tab, item.Key) && Tab.MaskNames;
        panel.Orientation = list ? Orientation.Horizontal : Orientation.Vertical;
        panel.Spacing = list ? 8 : 4;
        panel.Width = list ? Math.Max(120, Data.Width / Scale - 36) : size + 34; // lista: um item por linha
        panel.Height = list ? 28 : size + 40;
        panel.Margin = new Thickness(list ? 1 : Tab.Spacing / 2.0);
        var image = new Image { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        var style = manager.Settings.PrivacyStyle;
        var cover = style != "blur" && Masked(Tab, item.Key) && Tab.MaskIcons;
        panel.Children.Add(cover ? Cover(style, size) : image);
        panel.Children.Add(hideName
            ? new Border { Height = 6, Width = list ? 80 : size * 0.7, CornerRadius = new(3), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(Color.FromArgb((byte)(style == "none" ? 0 : 60), 128, 128, 128)) }
            : new TextBlock { Text = item.Name, FontSize = 12, Width = list ? panel.Width - size - 12 : double.NaN, MaxLines = list ? 1 : 2, TextWrapping = list ? TextWrapping.NoWrap : TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = list ? TextAlignment.Left : TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        ToolTipService.SetToolTip(panel, hideName ? null : item.Name);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(panel, hideName ? "Item oculto" : item.Name);
        if (!cover) _ = LoadIcon(panel, image, item.Key, (int)(size * Scale));
    }

    /// <summary>O que fica no lugar do ícone escondido, nos estilos sem desfoque.</summary>
    static Border Cover(string style, int size)
    {
        var tile = new Border { Width = size, Height = size, CornerRadius = new(size / 4.0), VerticalAlignment = VerticalAlignment.Center };
        SolidColorBrush Gray(byte alpha) => new(Color.FromArgb(alpha, 128, 128, 128));
        if (style == "line") (tile.BorderBrush, tile.BorderThickness) = (Gray(150), new(1.5));
        else if (style is "block" or "lock") tile.Background = Gray((byte)(style == "block" ? 80 : 40));
        if (style == "lock") tile.Child = new FontIcon { Glyph = "\uE72E", FontSize = size * 0.42, Opacity = 0.6 };
        return tile;
    }

    void Hook(StackPanel panel)
    {
        panel.Tag = "";
        string Key() => (string)panel.Tag;
        void Point(string? key)
        {
            if (!IsButton || Tab.Reveal != "hover" || !(manager.Settings.Privacy || Tab.AlwaysPrivate)) return;
            pointed = key;
            if (items.FirstOrDefault(i => i.Key == Key()) is { } item) Fill(panel, item);
        }
        panel.PointerEntered += (_, _) => Point(Key());
        panel.PointerExited += (_, _) => Point(null);
        panel.DoubleTapped += (_, _) => { if (!Tab.SingleClick) manager.Open(Key(), Hwnd); };
        panel.Tapped += (_, _) => { if (Tab.SingleClick) manager.Open(Key(), Hwnd); };
        panel.RightTapped += (_, e) =>
        {
            e.Handled = true;
            var keys = SelectedKeys(Key());
            var fence = Tab;
            DispatcherQueue.TryEnqueue(() => manager.ShowItemMenu(keys, fence));
        };
        // Arraste do próprio XAML: o do Shell (SHDoDragDrop) não recebe o mouse numa janela WinUI e nunca terminava.
        panel.CanDrag = true;
        panel.DragStarting += (sender, e) =>
        {
            var keys = SelectedKeys(Key());
            (manager.Dragging, dragSource) = (keys, true);
            e.Data.RequestedOperation = DataPackageOperation.Copy | DataPackageOperation.Link; // nunca tira o arquivo do desktop
            e.Data.SetDataProvider(StandardDataFormats.StorageItems, request => _ = Provide(request, keys)); // só lê os arquivos se alguém de fora pedir
        };
        panel.DropCompleted += (_, _) => DispatcherQueue.TryEnqueue(() => // depois do Drop, que também é adiado
        {
            (manager.Dragging, dragSource) = (null, false);
            manager.CloseOutside();
        });
    }

    static async Task Provide(DataProviderRequest request, IReadOnlyList<string> keys)
    {
        var deferral = request.GetDeferral();
        var found = new List<Windows.Storage.IStorageItem>();
        foreach (var key in keys)
            try
            {
                if (Directory.Exists(key)) found.Add(await Windows.Storage.StorageFolder.GetFolderFromPathAsync(key));
                else if (File.Exists(key)) found.Add(await Windows.Storage.StorageFile.GetFileFromPathAsync(key));
            }
            catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException) { }
        request.SetData(found);
        deferral.Complete();
    }

    async Task LoadIcon(StackPanel panel, Image image, string key, int pixels)
    {
        var masked = Masked(Tab, key) && Tab.MaskIcons;
        if (await IconLoader.Get(key, pixels, !Tab.HideOverlays || DesktopItems.DisguisedLink(key)) is not { } icon || (string)panel.Tag != key) return;
        if (masked) icon = IconLoader.Blur(icon);
        if (!bitmaps.TryGetValue(icon, out var bitmap))
        {
            bitmap = new WriteableBitmap(icon.Width, icon.Height);
            using (var stream = bitmap.PixelBuffer.AsStream()) stream.Write(icon.Pixels);
            bitmaps.Add(icon, bitmap);
        }
        image.Source = bitmap;
    }

    /// <summary>A seleção, se o item clicado faz parte dela; senão só ele.</summary>
    List<string> SelectedKeys(string clicked)
    {
        var keys = grid.SelectedItems.OfType<DesktopItem>().Select(i => i.Key).ToList();
        return keys.Contains(clicked) ? keys : [clicked];
    }

    // ---------- arrastar e soltar ----------

    void OnDragOver(DragEventArgs e, Fence target)
    {
        if (manager.Dragging is null && !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        // Sempre "copiar": quem move (quando for o caso) é o próprio Shell, nunca o programa de origem.
        e.AcceptedOperation = DataPackageOperation.Copy;
        // Quando o Shell vai mover ou copiar de verdade, não mostrar o sinal de cópia.
        e.DragUIOverride.IsGlyphVisible = false;
        e.DragUIOverride.Caption = target.Folder is { } folder
            ? $"Mover/copiar para a pasta {Path.GetFileName(folder.TrimEnd('\\'))}"
            : manager.Dragging?.All(manager.Items.ContainsKey) == true ? $"Para {target.Title}" : $"Para a Área de Trabalho ({target.Title})";
    }

    async void OnDrop(DragEventArgs e, Fence target)
    {
        if (manager.Dragging is { } keys)
        {
            var before = target == Tab && target.Folder is null ? ItemAfter(e, keys) : null; // a posição do mouse só vale dentro do evento
            DispatcherQueue.TryEnqueue(() => manager.Drop(keys, target, learn: true, before));
            return;
        }
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var deferral = e.GetDeferral();
        try
        {
            var paths = (await e.DataView.GetStorageItemsAsync()).Select(i => i.Path).Where(p => p.Length > 0).ToList();
            if (paths.Count > 0) manager.Drop(paths, target);
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException) { }
        finally { deferral.Complete(); }
    }

    /// <summary>O item antes do qual os arrastados entram; nulo = no fim.</summary>
    string? ItemAfter(DragEventArgs e, IReadOnlyList<string> moving)
    {
        var at = e.GetPosition(grid);
        var shownItems = (IReadOnlyList<DesktopItem>)grid.ItemsSource;
        var found = false;
        for (var i = 0; i < shownItems.Count; i++)
        {
            if (!found && grid.ContainerFromIndex(i) is FrameworkElement box)
            {
                var origin = box.TransformToVisual(grid).TransformPoint(default);
                var bottom = origin.Y + box.ActualHeight;
                found = Tab.ListMode ? at.Y < origin.Y + box.ActualHeight / 2
                    : at.Y < origin.Y || (at.Y < bottom && at.X < origin.X + box.ActualWidth / 2);
            }
            // Soltar em cima do próprio item arrastado: vale o primeiro que vem depois.
            if (found && !moving.Contains(shownItems[i].Key)) return shownItems[i].Key;
        }
        return null;
    }

    // ---------- mover e redimensionar ----------

    int HitEdges(Windows.Foundation.Point p)
    {
        if (Data.RolledUp || IsButton) return 0;
        const int grip = 6;
        var hit = (p.X < grip ? 1 : 0) | (p.Y < grip ? 2 : 0) | (p.X > root.ActualWidth - grip ? 4 : 0) | (p.Y > root.ActualHeight - grip ? 8 : 0);
        return manager.Settings.AutoSize ? hit & 5 : hit; // no ajuste automático só a largura é manual
    }

    void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(root);
        if (!point.Properties.IsLeftButtonPressed) return;
        if (Mini && manager.Settings.IconClick) { Hover(true); e.Handled = true; return; } // modo de abrir com clique
        // Botão ainda fechado (logo depois de soltar a linha, o mouse não abre nada por um instante): o clique já agarra a linha.
        edges = Mini ? 0 : HitEdges(point.Position);
        var pad = Mini ? default : RowPadding();
        var onStrip = point.Position.X < pad.Left || point.Position.X > root.ActualWidth - pad.Right || point.Position.Y > root.ActualHeight - pad.Bottom;
        if (edges == 0 && !Mini && point.Position.Y > header.ActualHeight && !onStrip) return;
        if (edges == 0 && DoubleClicked()) { RollUpByClick(); e.Handled = true; return; }
        GetCursorPos(out dragFrom);
        dragStart = Frame;
        if (InRow) { rowStart = RowStart; rowTo = null; }
        var group = edges == 0 && selected ? manager.SelectedFences : [this];
        dragging = group.Select(f => (f, f.Frame)).ToList();
        root.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (dragging is null)
        {
            if (IsButton && !hovered) WantHover();
            if (InRow && hovered && search.Visibility != Visibility.Visible && OverOtherButton()) { Hover(false); return; }
            var at = HitEdges(e.GetCurrentPoint(root).Position);
            root.Cursor(at switch
            {
                1 or 4 => InputSystemCursorShape.SizeWestEast,
                2 or 8 => InputSystemCursorShape.SizeNorthSouth,
                3 or 12 => InputSystemCursorShape.SizeNorthwestSoutheast,
                6 or 9 => InputSystemCursorShape.SizeNortheastSouthwest,
                _ => InputSystemCursorShape.Arrow,
            });
            return;
        }
        GetCursorPos(out var now);
        int dx = now.X - dragFrom.X, dy = now.Y - dragFrom.Y;
        var others = manager.Boxes(dragging.Select(d => d.Fence).ToList());
        var areas = FenceManager.Areas();
        if (edges != 0)
        {
            var box = Layout.SnapResize(dragStart, dx, dy, edges, (int)(160 * Scale), HeaderHeight + 40, others, areas);
            SetWindowPos(Hwnd, 0, box.X, box.Y, box.W, box.H, 0x14); // NOZORDER | NOACTIVATE
            height = box.H;
            return;
        }
        if (dx == 0 && dy == 0) return;
        if (InRow)
        {
            if (Math.Abs(dx) + Math.Abs(dy) <= 8) return;
            // Arrastando a linha a caixa fecha: aberta, ela deixava imagens fantasma na tela. Abre de novo ao soltar.
            rowDrag = true;
            if (hovered) Hover(false);
            var to = rowStart with { X = rowStart.X + dx, Y = rowStart.Y + dy };
            // Fora do evento do ponteiro: ao mudar de metade da tela a janela redimensiona.
            // Só o último ponto importa: um por evento do mouse enfileirava dezenas de movimentos e a linha chegava atrasada e torta.
            // Só o último ponto importa: um por evento do mouse enfileirava dezenas de movimentos e a linha chegava atrasada e torta.
            if (rowTo is null) DispatcherQueue.TryEnqueue(() => { if (rowTo is not { } last) return; rowTo = null; manager.MoveRow(last); });
            rowTo = to;
            return;
        }
        var stay = manager.DragAreas(dragStart); // sem a opção de passar de monitor, a cerca fica onde estava
        var moved = Layout.SnapMove(dragStart with { X = dragStart.X + dx, Y = dragStart.Y + dy }, others, stay);
        var batch = BeginDeferWindowPos(dragging.Count);
        foreach (var (fence, start) in dragging)
        {
            // Nada sai da tela: fora dela não daria para pegar de volta.
            var at = Layout.Clamp(start with { X = start.X + moved.X - dragStart.X, Y = start.Y + moved.Y - dragStart.Y }, stay);
            batch = DeferWindowPos(batch, fence.Hwnd, 0, at.X, at.Y, 0, 0, 0x15);
        }
        EndDeferWindowPos(batch);
    }

    bool OverOtherButton()
    {
        GetCursorPos(out var p);
        // Abas e a lupa moram no cabeçalho: ali passar o mouse não pode trocar de cerca.
        if (Strip == 2 && (manager.Members(Data).Count > 1 || p.X >= Frame.Right - (int)(40 * Scale))) return false;
        var hosts = Hosts;
        var mine = hosts.IndexOf(Data);
        var start = RowStart;
        return Enumerable.Range(0, hosts.Count).Any(i => i != mine && Layout.RowSlot(start, i, Side, Gap, manager.Settings.RowVertical) is var s && p.X >= s.X && p.X < s.Right && p.Y >= s.Y && p.Y < s.Bottom);
    }

    void EndDrag()
    {
        if (dragging is not { } group) return;
        dragging = null;
        if (rowDrag)
        {
            // Solto com o mouse ainda andando: os botões por onde ele passa abriam e fechavam. Por um instante ninguém abre; depois abre o que ficou sob o cursor.
            rowDragEnd = Environment.TickCount64;
            // Depois de soltar, abre o botão sob o cursor só quando o mouse para; com a mão passando, abria a caixa de qualquer botão do caminho.
            var wait = DispatcherQueue.CreateTimer();
            wait.Interval = TimeSpan.FromMilliseconds(150);
            var last = (X: int.MinValue, Y: int.MinValue);
            var checks = 0;
            var aligned = false;
            timers.Add(wait);
            wait.Tick += (_, _) =>
            {
                if (Environment.TickCount64 - rowDragEnd < 350) return;
                if (!aligned) { aligned = true; manager.RealignRow(); }
                GetCursorPos(out var c);
                if ((c.X, c.Y) == last || ++checks > 25) { timers.Remove(wait); wait.Stop(); if ((c.X, c.Y) == last) manager.HoverAt(c.X, c.Y); return; }
                last = (c.X, c.Y);
            };
            wait.Start();
        }
        rowDrag = false;
        GetCursorPos(out var p);
        // Clique sem arrasto não grava: a posição na tela pode estar ajustada à borda.
        if (p.X == dragFrom.X && p.Y == dragFrom.Y) return;
        // Soltar o título sobre o título de outra cerca junta as duas em abas.
        var moved = Math.Abs(p.X - dragFrom.X) + Math.Abs(p.Y - dragFrom.Y) > 8;
        if (edges == 0 && moved && !InRow && group.Count == 1 && manager.HeaderAt(p, this) is { } host)
        {
            manager.Join(Data, host.Data);
            return;
        }
        foreach (var (fence, start) in group)
        {
            var box = fence.Frame;
            // A posição da linha já foi guardada em MoveRow.
            if (InRow)
            {
                if (rowTo is { } last) { rowTo = null; manager.MoveRow(last); } // o último ponto ainda na fila
                manager.SettleRow();
                continue;
            }
            // Aberta a partir do botão, a janela pode ter sido empurrada para caber: vale só o deslocamento.
            if (IsButton) { fence.Data.X += box.X - start.X; fence.Data.Y += box.Y - start.Y; continue; }
            (fence.Data.X, fence.Data.Y, fence.Data.Width) = (box.X, box.Y, box.W);
            if (!fence.Data.RolledUp && !manager.Settings.AutoSize) fence.Data.Height = box.H;
        }
        if ((edges & 5) != 0) Tab.Columns = 0; // largura mexida à mão: volta a valer a largura
        manager.Moved();
        if (edges != 0) { LoadItems(); Reposition(); } // a largura muda as linhas
    }

    /// <summary>
    /// Acompanha a linha arrastada. Durante o arrasto os botões fechados andam rígidos (a janela e o recorte mantêm a mesma distância do botão):
    /// perto da borda cada janela era empurrada de um jeito e o botão só se ajustava no quadro seguinte, deixando a linha torta, com cópias dos ícones.
    /// Ao soltar (settle) cada janela volta ao lugar certo de uma vez. Todas mudam juntas, não uma de cada vez.
    /// </summary>
    public static void FollowAll(IReadOnlyCollection<FenceWindow> all, bool settle = false)
    {
        var batch = BeginDeferWindowPos(all.Count);
        var placed = new List<(FenceWindow Window, Box Box)>();
        var refresh = new List<(FenceWindow Window, Box Slot, Box Box)>();
        var open = new List<FenceWindow>();
        var heldFix = new List<(FenceWindow Window, Box Slot, Box Box)>();
        foreach (var w in all)
        {
            var slot = w.Slot;
            Box box;
            if (!w.Mini)
            {
                // A caixa aberta (a que se segura) anda no mesmo lote, rígida; refazer o conteúdo dela a cada passo a deixava atrasada ou adiantada em relação às outras.
                if (settle || !w.InRow || w.slotAt == default) { open.Add(w); continue; }
                GetWindowRect(w.Hwnd, out var held);
                // A caixa não sai da tela (na borda direita ela era cortada); o botão dentro dela compensa pela margem.
                box = Layout.Clamp(new(held.Left + slot.X - w.slotAt.X, held.Top + slot.Y - w.slotAt.Y, held.Right - held.Left, held.Bottom - held.Top), FenceManager.Areas());
                w.slotAt = slot;
                heldFix.Add((w, slot, box));
                if (batch != 0) batch = DeferWindowPos(batch, w.Hwnd, 0, box.X, box.Y, box.W, box.H, 0x114);
                placed.Add((w, box));
                continue;
            }
            if (!settle && w.clip != default)
            {
                GetWindowRect(w.Hwnd, out var now);
                box = new(slot.X - w.clip.L, slot.Y - w.clip.T, now.Right - now.Left, now.Bottom - now.Top);
            }
            else
            {
                box = Layout.RowPanel(slot, w.AreaOf(slot), w.TargetWidth(), w.TargetHeight(), w.Vertical).Window;
                w.stripAt = w.Edge;
                // Todos passam pelo mesmo ajuste (somem e voltam juntos): se só os que mudavam piscassem, uns piscavam e outros não.
                refresh.Add((w, slot, box));
                // Esconde já: a janela vai mudar de lugar e o botão dentro dela só se ajusta um quadro depois; sem isto aparecia espalhado.
                w.clip = (0, 0, 0, 0);
                SetWindowRgn(w.Hwnd, CreateRectRgn(0, 0, 0, 0), true);
            }
            w.slotAt = slot;
            if (batch != 0) batch = DeferWindowPos(batch, w.Hwnd, 0, box.X, box.Y, box.W, box.H, 0x114); // NOZORDER | NOACTIVATE
            placed.Add((w, box));
        }
        // Se o lote falhar (o Windows descarta tudo), move uma a uma: melhor torto por um instante do que parada.
        if (batch == 0 || !EndDeferWindowPos(batch))
            foreach (var (w, box) in placed) SetWindowPos(w.Hwnd, 0, box.X, box.Y, box.W, box.H, 0x114);
        foreach (var (w, slot, box) in heldFix)
            w.tile.Margin = new((slot.X - box.X) / w.Scale, (slot.Y - box.Y) / w.Scale, 0, 0);
        foreach (var (w, slot, box) in refresh)
        {
            // Passando da metade da tela a caixa troca de lado: o lugar do botão dentro da janela muda.
            w.root.Margin = new((slot.X - box.X) / w.Scale, (slot.Y - box.Y) / w.Scale, 0, 0);
        }
        if (refresh.Count > 0)
        {
            // Mostra de novo quando o XAML já se ajustou.
            var show = refresh[0].Window.DispatcherQueue.CreateTimer();
            show.Interval = TimeSpan.FromMilliseconds(70);
            show.IsRepeating = false;
            // Guardado num campo estático: um relógio sem referência pode ser coletado antes de disparar e os botões nunca voltariam.
            timers.Add(show);
            show.Tick += (_, _) => { timers.Remove(show); foreach (var (w, _, _) in refresh) w.Clip(); };
            show.Start();
        }
        foreach (var w in open) w.Reposition();
    }

    void MiniOffset()
    {
        var (slot, window) = (Slot, Place());
        root.Margin = Mini ? new((slot.X - window.X) / Scale, (slot.Y - window.Y) / Scale, 0, 0) : default;
    }

    /// <summary>Traz a cerca para dentro da tela sem gravar a posição.</summary>
    public void Reposition()
    {
        StopAnimation();
        // Abrindo: a janela (já do tamanho da caixa) recebe o conteúdo e a região abre juntos. Fechando: o conteúdo some antes de a região encolher.
        var opening = IsButton && !Mini;
        if (!opening) Refresh();
        var box = Place();
        SetWindowPos(Hwnd, 0, box.X, box.Y, box.W, box.H, IsButton ? 0x114u : 0x14u); // NOZORDER | NOACTIVATE (| NOCOPYBITS no botão)
        height = box.H;
        if (opening) Refresh();
        Clip();
        slotAt = Slot;
        stripAt = IsButton ? Edge : 0;

        void Refresh()
        {
            ApplyMode();
            header.Height = HeaderHeight / Scale;
        }
    }

    [DllImport("user32")] static extern uint GetDoubleClickTime();
    [DllImport("user32")] static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32")] static extern bool GetWindowRect(nint hwnd, out WindowRect r);
    [DllImport("user32")] static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);
    [DllImport("gdi32")] static extern nint CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32")] static extern int CombineRgn(nint to, nint a, nint b, int mode);
    [DllImport("gdi32")] static extern bool DeleteObject(nint handle);
    [StructLayout(LayoutKind.Sequential)] struct WindowRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] static extern nint BeginDeferWindowPos(int count);
    [DllImport("user32")] static extern nint DeferWindowPos(nint batch, nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32")] static extern bool EndDeferWindowPos(nint batch);
}
