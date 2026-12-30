using DeskFences.Config;
using DeskFences.Core;
using DeskFences.Models;
using DeskFences.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Win32;

namespace DeskFences.Controls;

static class SettingsWindow
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static Window? window;

    // Nome, cor de fundo, cor do título, tema. Nulo em tudo = Original (segue o Windows).
    static readonly (string Name, string? Back, string? Text, string Theme)[] presets =
    [
        ("Noite", "#101826", "#E6EDF7", "dark"), ("Oceano", "#0F3A52", "#D6F1FF", "dark"), ("Aurora", "#2A1E4A", "#E9DDFF", "dark"), ("Jade", "#0F3D31", "#D5F7E8", "dark"),
        ("Grafite", "#1E1E1E", "#EDEDED", "dark"), ("Âmbar", "#5A3410", "#FFE7C2", "dark"), ("Rubi", "#5A1530", "#FFD9E4", "dark"), ("Branco", "#FFFFFF", "#1A1A1A", "light"),
        ("Marfim", "#FBF1DC", "#3A2F1A", "light"), ("Gelo", "#DCEFFB", "#12344A", "light"), ("Original", null, null, "auto"),
    ];

    // Termos da busca do menu lateral: o que a pessoa digita -> página.
    static readonly (string Term, string Page)[] searchIndex =
    [
        ("Iniciar com o Windows", "Geral"), ("Ocultar ícones do Windows", "Geral"), ("Duplo clique oculta as cercas", "Geral"), ("Busca com clique do meio", "Geral"),
        ("Modo privacidade", "Geral"), ("Desfoque, contorno, cadeado", "Geral"),
        ("Nova cerca", "Cercas"), ("Portal de pasta", "Cercas"), ("Excluir cerca", "Cercas"), ("Ajuste automático", "Cercas"), ("Recolher com duplo clique", "Cercas"),
        ("Predefinições de cor", "Temas"), ("Noite, Oceano, Jade, Rubi", "Temas"),
        ("Fonte e tamanho do título", "Aparência"), ("Tamanho dos ícones", "Aparência"), ("Cor de fundo", "Aparência"), ("Opacidade", "Aparência"), ("Arredondamento", "Aparência"), ("Colunas de ícones", "Aparência"), ("Mostrar como lista", "Aparência"),
        ("Cercas como botões", "Botões"), ("Animação", "Botões"), ("Estilo dos botões", "Botões"), ("Lixeira", "Botões"),
        ("Botões em linha", "Posição"), ("Outro monitor", "Posição"), ("Salvar layout", "Posição"), ("Restaurar layout", "Posição"),
        ("Organização inteligente", "Organização"), ("Regras", "Organização"),
        ("Atalhos de teclado", "Atalhos"), ("Peek", "Atalhos"),
        ("Atualizações", "Sobre"), ("Versão", "Sobre"), ("Pasta de configuração", "Sobre"),
    ];

    public static void Open(FenceManager manager, TrayIcon tray, Action iconsChanged)
    {
        if (window is not null)
        {
            window.Activate();
            Interop.Native.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(window));
            return;
        }
        var settings = manager.Settings;
        var scroll = new ScrollViewer();
        var nav = new NavigationView
        {
            IsSettingsVisible = false, IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            PaneDisplayMode = NavigationViewPaneDisplayMode.Left, IsPaneToggleButtonVisible = false, OpenPaneLength = 220,
            Content = scroll,
        };

        StackPanel Page(string heading, string subtitle)
        {
            var panel = new StackPanel { Padding = new(32, 24, 32, 32), Spacing = 4, Width = 664, HorizontalAlignment = HorizontalAlignment.Left };
            panel.Children.Add(new TextBlock { Text = heading, FontSize = 28, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            panel.Children.Add(new TextBlock { Text = subtitle, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new(0, 0, 0, 8) });
            scroll.Content = panel;
            return panel;
        }
        TextBlock Note(Panel panel, string text)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, FontSize = 12, Margin = new(0, 4, 0, 4) };
            panel.Children.Add(block);
            return block;
        }
        Button Button(Panel panel, string text, Action action, bool primary = false)
        {
            var button = new Button { Content = text };
            if (primary) button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            button.Click += (_, _) => action();
            panel.Children.Add(button);
            return button;
        }
        void Section(Panel panel, string text) => panel.Children.Add(new TextBlock { Text = text, FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new(0, 24, 0, 4) });
        Border Box(Panel panel, UIElement content)
        {
            var card = new Border
            {
                Child = content, Padding = new(16, 10, 12, 10), MinHeight = 60, CornerRadius = new(4), BorderThickness = new(1),
                Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
                BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            };
            panel.Children.Add(card);
            return card;
        }
        void Card(Panel panel, string title, string description, params FrameworkElement[] controls)
        {
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = title, FontSize = 14, TextWrapping = TextWrapping.Wrap } } };
            if (description.Length > 0) text.Children.Add(new TextBlock { Text = description, FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap });
            var row = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new() } };
            row.Children.Add(text);
            foreach (var control in controls)
            {
                row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                control.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(control, row.ColumnDefinitions.Count - 1);
                row.Children.Add(control);
            }
            Box(panel, row);
        }
        ToggleSwitch Switch(Panel panel, string title, string description, bool current, Action<bool> set)
        {
            var toggle = new ToggleSwitch { IsOn = current, OnContent = "", OffContent = "", MinWidth = 0 };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toggle, title);
            toggle.Toggled += (_, _) => { set(toggle.IsOn); manager.Save(); };
            Card(panel, title, description, toggle);
            return toggle;
        }
        Button Act(Panel panel, string title, string description, string text, Action action)
        {
            var button = new Button { Content = text, MinWidth = 110 };
            button.Click += (_, _) => action();
            Card(panel, title, description, button);
            return button;
        }

        void General()
        {
            var page = Page("Geral", "Início, Área de trabalho e privacidade.");
            Section(page, "Sistema");
            Switch(page, "Iniciar com o Windows", "", StartsWithWindows(), SetStartup);
            Section(page, "Área de trabalho");
            Switch(page, "Ocultar os ícones do Windows", "Mostra só os ícones das cercas.", settings.HideIcons, v => { settings.HideIcons = v; iconsChanged(); });
            Switch(page, "Ocultar com duplo clique", "Duplo clique no papel de parede.", settings.QuickHide, v =>
            {
                settings.QuickHide = v;
                if (!v && manager.Hidden) manager.ToggleHidden(); // senão ficariam escondidas sem o duplo clique
            });
            Switch(page, "Busca com clique do meio", "Clique do meio no papel de parede.", settings.MiddleClickPalette, v => settings.MiddleClickPalette = v);
            Section(page, "Privacidade");
            Switch(page, "Modo privacidade", "Oculta nomes e ícones até passar o mouse.", settings.Privacy, v => { if (v != settings.Privacy) manager.TogglePrivacy(); });
            var privacy = new ComboBox { MinWidth = 220 };
            foreach (var (text, value) in new[] { ("Desfoque suave", "blur"), ("Contorno", "line"), ("Bloco liso", "block"), ("Cadeado", "lock"), ("Invisível", "none") })
                privacy.Items.Add(new ComboBoxItem { Content = text, Tag = value, IsSelected = value == settings.PrivacyStyle });
            privacy.SelectionChanged += (_, _) => { settings.PrivacyStyle = (string)((ComboBoxItem)privacy.SelectedItem).Tag; manager.Restyle(); manager.Save(); };
            Card(page, "Estilo da privacidade", "", privacy);
        }

        void Fences()
        {
            var page = Page("Cercas", "Crie, exclua e escolha como cada cerca aparece.");
            Section(page, "Criar");
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            Button(bar, "Nova cerca", () => { manager.NewFence(); Fences(); }, primary: true);
            Button(bar, "Novo portal de pasta...", manager.NewPortal);
            page.Children.Add(bar);
            Section(page, "Comportamento");
            Switch(page, "Ajuste automático", "O tamanho acompanha a quantidade de ícones.", settings.AutoSize, v => { settings.AutoSize = v; manager.Restyle(); });
            Switch(page, "Recolher com duplo clique", "Só nas cercas em caixa.", settings.DoubleClickRollUp, v => settings.DoubleClickRollUp = v)
                .IsEnabled = settings.Fences.Any(f => f.TabOf is null && !manager.IsButton(f));
            var all = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            Button(all, "Botões", () => { manager.SetIconMode(true); Fences(); });
            Button(all, "Caixas", () => { manager.SetIconMode(false); Fences(); });
            Card(page, "Mostrar todas como", "Vale para todas as cercas.", all);
            Section(page, "Suas cercas");
            foreach (var fence in settings.Fences.ToList())
            {
                var kind = fence.Folder is null ? $"{fence.Items.Count} itens" : "Portal: " + fence.Folder;
                var edit = new Button { Content = "Propriedades" };
                edit.Click += (_, _) => manager.Properties(fence);
                var delete = new Button { Content = "Excluir" };
                delete.Loaded += (_, _) => delete.Foreground = new SolidColorBrush(delete.ActualTheme == ElementTheme.Light ? Hex("#C42B1C") : Hex("#FF99A4")); // vermelho legível nos dois temas
                delete.Click += (_, _) => { manager.Delete(fence); Fences(); };
                delete.IsEnabled = fence.Folder is not null || settings.Fences.Count(f => f.Folder is null) > 1; // a última guarda os itens
                var controls = new List<FrameworkElement> { edit, delete };
                if (fence.TabOf is null)
                {
                    var shape = new ToggleSwitch { IsOn = manager.IsButton(fence), OnContent = "Botão", OffContent = "Caixa", MinWidth = 0 };
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(shape, $"{fence.Title} como botão");
                    shape.Toggled += (_, _) => manager.SetButton(fence, shape.IsOn);
                    controls.Add(shape);
                }
                Card(page, fence.Title, kind, [.. controls]);
            }
            Note(page, "Excluir não apaga arquivos: os itens vão para outra cerca. Arraste um título sobre outro para juntar em abas.");
        }

        void Themes()
        {
            var page = Page("Temas", "Cores prontas para todas as cercas.");
            Section(page, "Predefinições");
            var first = settings.Fences.FirstOrDefault() ?? settings.Defaults;
            var grid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
            for (var c = 0; c < 4; c++) grid.ColumnDefinitions.Add(new());
            for (var i = 0; i < presets.Length; i++)
            {
                var (name, back, text, theme) = presets[i];
                var current = first.Color == back && first.TitleColor == text && first.Theme == theme;
                var tile = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new(8), BorderThickness = new(current ? 2 : 1), Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"] };
                var swatch = new Border { Height = 40, CornerRadius = new(4), Background = back is null ? (Brush)Application.Current.Resources["CardBackgroundFillColorSecondaryBrush"] : new SolidColorBrush(Hex(back)) };
                var sample = new TextBlock { Text = "Aa", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = text is null ? 0.7 : 1 };
                if (text is not null) sample.Foreground = new SolidColorBrush(Hex(text));
                swatch.Child = sample;
                tile.Content = new StackPanel { Spacing = 6, Children = { swatch, new TextBlock { Text = name, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center } } };
                if (current) tile.BorderBrush = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
                tile.Click += (_, _) =>
                {
                    foreach (var fence in settings.Fences.Append(settings.Defaults)) (fence.Color, fence.TitleColor, fence.Theme) = (back, text, theme);
                    manager.Restyle();
                    manager.Save();
                    Themes();
                };
                Grid.SetRow(tile, i / 4);
                Grid.SetColumn(tile, i % 4);
                if (i % 4 == 0) grid.RowDefinitions.Add(new());
                grid.Children.Add(tile);
            }
            page.Children.Add(grid);
            Section(page, "Fundo");
            var opacity = new Slider { Width = 220, Minimum = 5, Maximum = 100, StepFrequency = 5, Value = first.Opacity * 100 };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(opacity, "Opacidade do fundo");
            opacity.ValueChanged += (_, e) =>
            {
                foreach (var fence in settings.Fences.Append(settings.Defaults)) fence.Opacity = e.NewValue / 100;
                manager.Restyle();
            };
            Card(page, "Opacidade do fundo", "", opacity);
        }

        void Appearance()
        {
            var page = Page("Aparência", "Título, ícones, cores e formato. Vale para todas as cercas.");
            var current = new Fence();
            current.CopyStyle(settings.Fences.FirstOrDefault() ?? settings.Defaults);
            page.Children.Add(Dialogs.Appearance(current, manager.Restyle, () => settings.Fences.Append(settings.Defaults), rows: true)); // grava ao fechar a janela
            var columns = new ComboBox { MinWidth = 220, PlaceholderText = "Cada cerca tem a sua" };
            var shared = settings.Fences.Select(f => f.Columns).Distinct().ToList();
            for (var n = 0; n <= 12; n++)
                columns.Items.Add(new ComboBoxItem { Content = n == 0 ? "Automático" : n == 1 ? "1 coluna" : $"{n} colunas", Tag = n, IsSelected = shared.Count == 1 && shared[0] == n });
            columns.SelectionChanged += (_, _) => { if (columns.SelectedItem is ComboBoxItem item) manager.SetAllColumns((int)item.Tag); };
            Card(page, "Colunas de ícones", "Ajusta a largura de cada cerca.", columns);
            Button? apply = null;
            apply = Act(page, "Igualar tudo", "Copia estes ajustes para todas as cercas.", "Aplicar a todas", () =>
            {
                apply!.Content = "Aplicado";
                foreach (var fence in settings.Fences.Append(settings.Defaults)) fence.CopyStyle(current);
                manager.Restyle();
                manager.Save();
            });
        }

        void Buttons()
        {
            var page = Page("Botões", "Cercas como botões pequenos.");
            Section(page, "Modo");
            ToggleSwitch? click = null;
            Switch(page, "Cercas como botões", "", settings.IconMode, v => { manager.SetIconMode(v); click!.IsEnabled = v; });
            click = Switch(page, "Abrir cerca só ao clicar", "Desligado, abre ao passar o mouse.", settings.IconClick, v => settings.IconClick = v);
            click.IsEnabled = settings.IconMode;
            ComboBox Animation(string current, Action<string> set)
            {
                var list = new ComboBox { MinWidth = 220 };
                foreach (var (text, value) in new[] { ("Desligada", "off"), ("Brilho", "glow"), ("Vibrar", "pop"), ("Brilho e vibrar", "both") })
                    list.Items.Add(new ComboBoxItem { Content = text, Tag = value, IsSelected = value == current });
                list.SelectionChanged += (_, _) => { set((string)((ComboBoxItem)list.SelectedItem).Tag); manager.Save(); };
                return list;
            }
            Card(page, "Animação do botão", "Quando a caixa abre.", Animation(settings.ButtonAnimation, v => settings.ButtonAnimation = v));
            Card(page, "Animação da caixa", "Fundo e contorno ao abrir.", Animation(settings.FenceAnimation, v => settings.FenceAnimation = v));
            Switch(page, "Abrir com um clique", "Desligado, abre com duplo clique.", settings.Fences.Append(settings.Defaults).All(f => f.SingleClick), v =>
            {
                foreach (var fence in settings.Fences.Append(settings.Defaults)) fence.SingleClick = v;
            });
            Section(page, "Formato");
            var style = new ComboBox { MinWidth = 220 };
            var colour = new ComboBox { MinWidth = 220 };
            bool Coloured() => settings.IconStyle is "color" or "accent";
            foreach (var (text, value) in ButtonStyle.All) style.Items.Add(new ComboBoxItem { Content = text, Tag = value, IsSelected = value == settings.IconStyle });
            style.SelectionChanged += (_, _) => { settings.IconStyle = (string)((ComboBoxItem)style.SelectedItem).Tag; colour.IsEnabled = Coloured(); manager.Restyle(); manager.Save(); };
            Card(page, "Estilo", "", style);
            colour.IsEnabled = Coloured();
            foreach (var (text, value) in ButtonStyle.Colours) colour.Items.Add(new ComboBoxItem { Content = text, Tag = value, IsSelected = value == settings.IconColor });
            colour.SelectionChanged += (_, _) => { settings.IconColor = (string)((ComboBoxItem)colour.SelectedItem).Tag; ButtonStyle.Forget(); manager.Restyle(); manager.Save(); };
            Card(page, "Cor", "Nos estilos coloridos.", colour);
            var opacity = new Slider { Width = 220, Minimum = 20, Maximum = 100, StepFrequency = 5, Value = settings.IconOpacity * 100 };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(opacity, "Opacidade dos botões");
            opacity.ValueChanged += (_, e) => { settings.IconOpacity = e.NewValue / 100; manager.Repaint(); };
            Card(page, "Opacidade", "Vale também para a Lixeira.", opacity);
            Section(page, "Lixeira");
            Switch(page, "Lixeira fora das cercas", "Botão no canto inferior direito; arraste itens até ele para excluir.", settings.TrashButton, manager.SetTrashButton);
        }

        void Position()
        {
            var page = Page("Posição", "Linha de botões, monitor e layout salvo.");
            Section(page, "Linha de botões");
            ToggleSwitch? upright = null;
            var monitor = new ComboBox { MinWidth = 220 };
            var row = Switch(page, "Botões em linha", "Juntos numa fileira; arraste para mover todos.", settings.IconRow, v => { settings.IconRow = v; manager.Restyle(); upright!.IsEnabled = v; monitor.IsEnabled = v && monitor.Items.Count > 1; });
            upright = Switch(page, "Linha na vertical", "Um embaixo do outro.", settings.RowVertical, v => { settings.RowVertical = v; manager.Restyle(); });
            Switch(page, "Passar para outro monitor", "Ao arrastar até a borda.", settings.RowAcrossMonitors, v => settings.RowAcrossMonitors = v);
            row.IsEnabled = settings.IconMode;
            upright.IsEnabled = settings.IconMode && settings.IconRow;
            var areas = FenceManager.Areas(); // o principal vem primeiro
            for (var i = 0; i < areas.Count; i++)
            {
                var side = areas[i].X < areas[0].X ? " (à esquerda)" : areas[i].X > areas[0].X ? " (à direita)" : "";
                monitor.Items.Add(new ComboBoxItem { Content = i == 0 ? "Principal" : $"Monitor {i + 1}{side}" });
            }
            monitor.SelectedIndex = manager.RowMonitor;
            monitor.IsEnabled = settings.IconMode && settings.IconRow && areas.Count > 1;
            monitor.SelectionChanged += (_, _) => manager.RowToMonitor(monitor.SelectedIndex);
            Card(page, "Monitor", "", monitor);
            Section(page, "Layout salvo");
            Button? save = null;
            save = Act(page, "Salvar o layout atual", $"Guardado por resolução. Atual: {settings.Resolution}.", "Salvar", () => { manager.SaveSnapshot(); save!.Content = "Salvo"; });
            Button? restore = null;
            restore = Act(page, "Restaurar o layout salvo", "Cercas e linha de botões voltam à posição salva.", "Restaurar",
                () => restore!.Content = manager.RestoreSnapshot() ? "Restaurado" : "Sem layout salvo");
        }

        void Organize()
        {
            var page = Page("Organização", "Para onde vão os itens novos.");
            Section(page, "Automática");
            Switch(page, "Organização inteligente", "Itens novos vão para a cerca do seu tipo.", settings.SmartOrganize, v => settings.SmartOrganize = v);
            Switch(page, "Aprender ao arrastar", "Repete o destino que você escolheu.", settings.LearnFromDrag, v => settings.LearnFromDrag = v);
            Act(page, "Organizar agora", "Nenhum arquivo é movido.", "Ver prévia", () => Preview(manager, Organize));
            Section(page, "Suas regras");
            Note(page, "A primeira regra que combinar decide a cerca. Valem antes da organização automática.");
            (string Text, string Value)[] types = [("Extensão (pdf, zip)", "extension"), ("Começa com", "prefix"), ("Nome contém", "name"), ("Mais antigo que (dias)", "older"), ("Mais novo que (dias)", "newer")];
            var virtualFences = settings.Fences.Where(f => f.Folder is null).ToList();
            if (manager.RuleList.Count == 0) Box(page, new TextBlock { Text = "Nenhuma regra ainda.", Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Center });
            foreach (var rule in manager.RuleList.ToList())
            {
                var target = virtualFences.FirstOrDefault(f => f.Id == rule.Fence || f.Title == rule.Fence)?.Title ?? rule.Fence;
                var remove = new Button { Content = "Remover" };
                remove.Click += (_, _) => { manager.RuleList.Remove(rule); SettingsStore.SaveRules(manager.RuleList); Organize(); };
                Card(page, $"{types.FirstOrDefault(t => t.Value == rule.Type).Text}: {rule.Value}", "Vai para " + target, remove);
            }
            Section(page, "Nova regra");
            var type = new ComboBox { Header = "Condição", Width = 200 };
            foreach (var (text, value) in types) type.Items.Add(new ComboBoxItem { Content = text, Tag = value });
            type.SelectedIndex = 0;
            var value2 = new TextBox { Header = "Valor", Width = 160 };
            var fence = new ComboBox { Header = "Vai para", Width = 200 };
            foreach (var f in virtualFences) fence.Items.Add(new ComboBoxItem { Content = f.Title, Tag = f.Id });
            fence.SelectedIndex = 0;
            foreach (var control in new FrameworkElement[] { type, value2, fence }) control.HorizontalAlignment = HorizontalAlignment.Stretch;
            type.Width = value2.Width = fence.Width = double.NaN;
            value2.PlaceholderText = "ex.: pdf";
            var fields = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new(), new(), new() } };
            for (var i = 0; i < 3; i++) { var control = new FrameworkElement[] { type, value2, fence }[i]; Grid.SetColumn(control, i); fields.Children.Add(control); }
            var form = new StackPanel { Spacing = 12, Children = { fields } };
            Button(form, "Adicionar regra", () =>
            {
                if (value2.Text.Trim().Length == 0) return;
                manager.RuleList.Add(new Rule { Type = (string)((ComboBoxItem)type.SelectedItem).Tag, Value = value2.Text.Trim(), Fence = (string)((ComboBoxItem)fence.SelectedItem).Tag });
                SettingsStore.SaveRules(manager.RuleList);
                Organize();
            }, primary: true);
            Box(page, form);
            Button? rules = null;
            rules = Act(page, "Aplicar regras agora", "", "Aplicar", () =>
            {
                var moved = 0;
                foreach (var item in manager.Items.Values)
                    if (Rules.Target(manager.RuleList, virtualFences, item.Key) is { } destination && !destination.Items.Contains(item.Key, StringComparer.OrdinalIgnoreCase))
                    {
                        manager.Drop([item.Key], destination);
                        moved++;
                    }
                rules!.Content = manager.RuleList.Count == 0 ? "Sem regras" : moved == 0 ? "Nada a mover" : $"{moved} movidos";
            });
        }

        void Keys()
        {
            var page = Page("Atalhos", "Clique no campo e aperte a nova combinação.");
            Section(page, "Teclas globais");
            Note(page, "Também dá para escrever, por exemplo, Ctrl+Alt+Space.");
            void Key(string header, string current, Action<string> set)
            {
                var box = new TextBox { Text = current, Width = 220, PlaceholderText = "Ex.: Ctrl+Alt+F8" };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, header);
                void Commit() { if (box.Text.Trim() != current) { current = box.Text.Trim(); set(current); manager.Save(); tray.RegisterHotkeys(settings); Keys(); } }
                box.LostFocus += (_, _) => Commit();
                box.KeyDown += (_, e) =>
                {
                    if (e.Key == Windows.System.VirtualKey.Enter) { Commit(); return; }
                    if (Combo(e.Key) is { } combo) { box.Text = combo; e.Handled = true; Commit(); } // aperta a combinação em vez de digitar
                };
                Card(page, header, "", box);
            }
            Key("Busca rápida", settings.PaletteKey, v => settings.PaletteKey = v);
            Key("Trazer as cercas para a frente", settings.PeekKey, v => settings.PeekKey = v);
            Key("Modo privacidade", settings.PrivacyKey, v => settings.PrivacyKey = v);
            if (tray.FailedHotkeys.Length > 0) Note(page, "Não registrados: " + tray.FailedHotkeys);
        }

        void About()
        {
            var page = Page("Sobre", "Atualizações e arquivos.");
            page.Children.Add(new TextBlock { Text = "DeskFences", FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new(0, 8, 0, 0) });
            page.Children.Add(new TextBlock { Text = $"Versão {Updater.Current}", Opacity = 0.7, Margin = new(0, 0, 0, 8) });
            Button? check = null;
            check = Act(page, "Atualizações", "", "Procurar", async () =>
            {
                check!.IsEnabled = false;
                check.Content = "Procurando...";
                try
                {
                    if (await Updater.Check() is { } release) { Updater.Prompt(release); check.Content = "Procurar"; }
                    else check.Content = "Atualizado";
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { check.Content = "Sem resposta"; }
                check.IsEnabled = true;
            });
            Switch(page, "Procurar atualizações ao abrir", "", settings.CheckUpdates, v => settings.CheckUpdates = v);
            Act(page, "Pasta de configuração", "Ajustes, regras e layouts.", "Abrir", () =>
            {
                Directory.CreateDirectory(ConfigPaths.Root);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ConfigPaths.Root) { UseShellExecute = true })?.Dispose();
            });
            Note(page, "Funciona sem conta. A internet é usada só para procurar atualizações.");
        }

        var pages = new (string Group, string Name, string Glyph, Action Show)[]
        {
            ("SISTEMA", "Geral", "\uE713", General), ("SISTEMA", "Cercas", "\uF0E2", Fences), ("SISTEMA", "Organização", "\uE8CB", Organize),
            ("VISUAL", "Temas", "\uE790", Themes), ("VISUAL", "Aparência", "\uE771", Appearance), ("VISUAL", "Botões", "\uE739", Buttons), ("VISUAL", "Posição", "\uE7C9", Position),
            ("AJUDA", "Atalhos", "\uE765", Keys), ("AJUDA", "Sobre", "\uE946", About),
        };
        var items = new Dictionary<string, NavigationViewItem>();
        string? group = null;
        foreach (var page in pages)
        {
            if (page.Group != group) { group = page.Group; nav.MenuItems.Add(new NavigationViewItemHeader { Content = group }); }
            var item = new NavigationViewItem { Content = page.Name, Tag = page.Show, Icon = new FontIcon { Glyph = page.Glyph } };
            items[page.Name] = item;
            nav.MenuItems.Add(item);
        }
        nav.SelectionChanged += (_, e) => ((Action)((NavigationViewItem)e.SelectedItem).Tag)();
        nav.Loaded += (_, _) => nav.SelectedItem = items["Geral"]; // antes de carregar, lança "Elemento não encontrado"

        var real = settings.Fences.Where(f => f.TabOf is null).ToList();
        nav.PaneHeader = new TextBlock
        {
            Text = $"{real.Count(f => f.Folder is null)} cercas · {real.Count(f => f.Folder is not null)} portais · {settings.Fences.Where(f => f.Folder is null).Sum(f => f.Items.Count)} itens",
            Opacity = 0.7, FontSize = 12, Margin = new(16, 8, 16, 8),
        };
        var search = new AutoSuggestBox { PlaceholderText = "Buscar (Ctrl+K)", QueryIcon = new SymbolIcon(Symbol.Find) };
        string Label((string Term, string Page) entry) => $"{entry.Term} · {entry.Page}";
        search.TextChanged += (_, e) =>
        {
            if (e.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
            var text = search.Text.Trim();
            search.ItemsSource = text.Length == 0 ? null : searchIndex.Where(s => s.Term.Contains(text, StringComparison.CurrentCultureIgnoreCase) || s.Page.Contains(text, StringComparison.CurrentCultureIgnoreCase)).Select(Label).ToList();
        };
        search.QuerySubmitted += (_, e) =>
        {
            var chosen = e.ChosenSuggestion as string ?? (search.ItemsSource as List<string>)?.FirstOrDefault();
            if (chosen is null) return;
            nav.SelectedItem = items[searchIndex.First(s => Label(s) == chosen).Page];
            search.Text = "";
            search.ItemsSource = null;
        };
        nav.AutoSuggestBox = search;
        var focusSearch = new KeyboardAccelerator { Key = Windows.System.VirtualKey.K, Modifiers = Windows.System.VirtualKeyModifiers.Control };
        focusSearch.Invoked += (_, e) => { search.Focus(FocusState.Programmatic); e.Handled = true; };
        nav.KeyboardAccelerators.Add(focusSearch);
        nav.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden; // sem a dica "Ctrl+K" ao passar o mouse

        window = Dialogs.Show("DeskFences", nav, 980, 720);
        // A bandeja e os atalhos também mudam opções: ao voltar para a janela, redesenha a aba se algo mudou.
        string State() => $"{settings.Privacy}{settings.IconMode}{settings.IconRow}" + string.Concat(settings.Fences.Select(f => f.Id + f.AsBox));
        var seen = State();
        window.Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) seen = State();
            else if (seen != State() && nav.SelectedItem is NavigationViewItem item)
            {
                seen = State();
                ((Action)item.Tag)();
            }
        };
        window.Closed += (_, _) => { window = null; manager.Save(); };
    }

    // Combinação apertada agora (ex.: "Ctrl+Alt+F8"); nulo se faltar modificador ou a tecla não for letra, número, F1-F24 ou Espaço.
    static string? Combo(Windows.System.VirtualKey key)
    {
        string? name = key switch
        {
            >= Windows.System.VirtualKey.A and <= Windows.System.VirtualKey.Z => key.ToString(),
            >= Windows.System.VirtualKey.Number0 and <= Windows.System.VirtualKey.Number9 => ((int)key - (int)Windows.System.VirtualKey.Number0).ToString(),
            >= Windows.System.VirtualKey.F1 and <= Windows.System.VirtualKey.F24 => key.ToString(),
            Windows.System.VirtualKey.Space => "Space",
            _ => null,
        };
        static bool Down(Windows.System.VirtualKey k) => Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        var mods = new List<string>();
        if (Down(Windows.System.VirtualKey.Control)) mods.Add("Ctrl");
        if (Down(Windows.System.VirtualKey.Menu)) mods.Add("Alt");
        if (Down(Windows.System.VirtualKey.Shift)) mods.Add("Shift");
        if (Down(Windows.System.VirtualKey.LeftWindows) || Down(Windows.System.VirtualKey.RightWindows)) mods.Add("Win");
        return name is null || mods.Count == 0 ? null : string.Join('+', [.. mods, name]);
    }

    static Windows.UI.Color Hex(string value) =>
        Windows.UI.Color.FromArgb(255, Convert.ToByte(value[1..3], 16), Convert.ToByte(value[3..5], 16), Convert.ToByte(value[5..7], 16));

    static void Preview(FenceManager manager, Action done)
    {
        var moves = manager.Plan();
        var list = new StackPanel { Spacing = 4 };
        foreach (var group in moves.GroupBy(m => m.Category))
        {
            var created = SmartCategorizer.Find(manager.Settings.Fences, group.Key.Kind, manager.Categories) is null ? " (cerca nova)" : "";
            list.Children.Add(new TextBlock { Text = $"{group.Key.Title}{created}: {group.Count()}", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new(0, 8, 0, 0) });
            foreach (var move in group) list.Children.Add(new TextBlock { Text = move.From.Length > 0 ? $"{move.Item.Name}  (de {move.From})" : move.Item.Name, TextTrimming = TextTrimming.CharacterEllipsis });
        }
        if (moves.Count == 0) list.Children.Add(new TextBlock { Text = "Tudo já está no lugar." });
        var apply = new Button { Content = "Aplicar", IsEnabled = moves.Count > 0 };
        var cancel = new Button { Content = "Cancelar" };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { apply, cancel } };
        var root = new Grid { Padding = new(20), RowSpacing = 12, RowDefinitions = { new() { Height = new(1, GridUnitType.Star) }, new() { Height = GridLength.Auto } } };
        var scroll = new ScrollViewer { Content = list };
        Grid.SetRow(buttons, 1);
        root.Children.Add(scroll);
        root.Children.Add(buttons);
        var preview = Dialogs.Show("Prévia da organização", root, 520, 640);
        apply.Click += (_, _) => { preview.Close(); manager.Organize(moves); if (window is not null) done(); };
        cancel.Click += (_, _) => preview.Close();
    }

    // O Gerenciador de Tarefas desativa a inicialização aqui, sem apagar a entrada em Run.
    const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    static bool StartsWithWindows()
    {
        using var run = Registry.CurrentUser.OpenSubKey(RunKey);
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        return run?.GetValue("DeskFences") is not null && !(approved?.GetValue("DeskFences") is byte[] { Length: > 0 } state && (state[0] & 1) == 1);
    }

    static void SetStartup(bool on)
    {
        using (var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true))
            approved?.DeleteValue("DeskFences", false);
        using var run = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) run.SetValue("DeskFences", $"\"{Environment.ProcessPath}\"");
        else run.DeleteValue("DeskFences", false);
    }
}
