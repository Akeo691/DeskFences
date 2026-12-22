using DeskFences.Config;
using DeskFences.Core;
using DeskFences.Models;
using DeskFences.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Win32;

namespace DeskFences.Controls;

/// <summary>A janela do aplicativo. Criada ao abrir e destruída ao fechar.</summary>
static class SettingsWindow
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static Window? window;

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
            PaneDisplayMode = NavigationViewPaneDisplayMode.Left, IsPaneToggleButtonVisible = false, OpenPaneLength = 200,
            Content = scroll,
        };

        StackPanel Page(string heading)
        {
            var panel = new StackPanel { Padding = new(28, 20, 28, 28), Spacing = 12, MaxWidth = 640 };
            panel.Children.Add(new TextBlock { Text = heading, FontSize = 24, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            scroll.Content = panel;
            return panel;
        }
        TextBlock Note(Panel panel, string text)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.7 };
            panel.Children.Add(block);
            return block;
        }
        Button Button(Panel panel, string text, Action action)
        {
            var button = new Button { Content = text };
            button.Click += (_, _) => action();
            panel.Children.Add(button);
            return button;
        }
        void Section(Panel panel, string text) => panel.Children.Add(new TextBlock { Text = text, FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new(0, 12, 0, 0) });
        Border Box(Panel panel, UIElement content)
        {
            var card = new Border
            {
                Child = content, Padding = new(16, 12, 16, 12), CornerRadius = new(6), BorderThickness = new(1),
                Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
                BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            };
            panel.Children.Add(card);
            return card;
        }
        void Card(Panel panel, string title, string description, params FrameworkElement[] controls)
        {
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap } } };
            if (description.Length > 0) text.Children.Add(new TextBlock { Text = description, FontSize = 12, Opacity = 0.65, TextWrapping = TextWrapping.Wrap });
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
            var page = Page("Geral");
            Section(page, "Cercas");
            Switch(page, "Ajuste automático", "O tamanho da cerca acompanha a quantidade de ícones.", settings.AutoSize, v => { settings.AutoSize = v; manager.Restyle(); });
            Switch(page, "Recolher com duplo clique", "Duplo clique no nome recolhe e expande. Vale só para cercas em caixa, não para botões.", settings.DoubleClickRollUp, v => settings.DoubleClickRollUp = v)
                .IsEnabled = settings.Fences.Any(f => f.TabOf is null && !manager.IsButton(f));
            Switch(page, "Modo privacidade", "Esconde nomes e ícones. Ao passar o mouse: no botão aparece só o item apontado; na caixa, a cerca toda. Outras opções em Aparência.", settings.Privacy, v => { if (v != settings.Privacy) manager.TogglePrivacy(); });
            var privacy = new ComboBox { MinWidth = 180 };
            foreach (var (text, value) in new[] { ("Desfoque suave", "blur"), ("Contorno", "line"), ("Bloco liso", "block"), ("Cadeado", "lock"), ("Invisível", "none") })
                privacy.Items.Add(new ComboBoxItem { Content = text, Tag = value, IsSelected = value == settings.PrivacyStyle });
            privacy.SelectionChanged += (_, _) => { settings.PrivacyStyle = (string)((ComboBoxItem)privacy.SelectedItem).Tag; manager.Restyle(); manager.Save(); };
            Card(page, "Aparência da privacidade", "Como ficam os ícones escondidos.", privacy);
            Section(page, "Área de Trabalho");
            Switch(page, "Ocultar os ícones do Windows", "Evita ver cada ícone duas vezes.", settings.HideIcons, v => { settings.HideIcons = v; iconsChanged(); });
            Switch(page, "Esconder as cercas", "Duplo clique no papel de parede esconde e mostra.", settings.QuickHide, v =>
            {
                settings.QuickHide = v;
                if (!v && manager.Hidden) manager.ToggleHidden(); // senão ficariam escondidas sem o duplo clique
            });
            Switch(page, "Busca rápida", "Clique do meio no papel de parede abre a busca.", settings.MiddleClickPalette, v => settings.MiddleClickPalette = v);
            Section(page, "Sistema");
            Switch(page, "Iniciar com o Windows", "", StartsWithWindows(), SetStartup);
            Switch(page, "Procurar atualizações ao abrir", "Consulta o GitHub cerca de 15 segundos depois de abrir.", settings.CheckUpdates, v => settings.CheckUpdates = v);
            Section(page, "Atualizações e arquivos");
            Button? check = null;
            check = Act(page, "Atualizações", $"Versão instalada: {Updater.Current}", "Procurar", async () =>
            {
                check!.IsEnabled = false;
                check.Content = "Procurando...";
                try
                {
                    if (await Updater.Check() is { } release) { Updater.Prompt(release); check.Content = "Procurar"; }
                    else check.Content = "Está atualizado ✓";
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { check.Content = "Sem resposta"; }
                check.IsEnabled = true;
            });
            Act(page, "Pasta de configuração", "Onde ficam os ajustes, as regras e os layouts.", "Abrir", () =>
            {
                Directory.CreateDirectory(ConfigPaths.Root);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ConfigPaths.Root) { UseShellExecute = true })?.Dispose();
            });
            Note(page, "Para o ícone ficar sempre visível perto do relógio: Configurações do Windows > Personalização > Barra de tarefas > Outros ícones da bandeja.");
        }

        void Buttons()
        {
            var page = Page("Botões");
            Section(page, "Modo");
            ToggleSwitch? row = null, upright = null, click = null;
            var monitor = new ComboBox { MinWidth = 180 };
            Switch(page, "Cercas como botões", "Cada cerca vira um botão pequeno.", settings.IconMode, v =>
            {
                manager.SetIconMode(v);
                row!.IsEnabled = click!.IsEnabled = v;
                upright!.IsEnabled = v && settings.IconRow;
                monitor.IsEnabled = v && settings.IconRow && monitor.Items.Count > 1;
            });
            click = Switch(page, "Abrir a cerca só com clique", "Desligado, a cerca abre ao passar o mouse.", settings.IconClick, v => settings.IconClick = v);
            ComboBox Animation(string current, Action<string> set)
            {
                var list = new ComboBox { MinWidth = 180 };
                foreach (var (text, value) in new[] { ("Desligada", "off"), ("Brilho", "glow"), ("Vibrar", "pop"), ("Brilho e vibrar", "both") })
                    list.Items.Add(new ComboBoxItem { Content = text, Tag = value, IsSelected = value == current });
                list.SelectionChanged += (_, _) => { set((string)((ComboBoxItem)list.SelectedItem).Tag); manager.Save(); };
                return list;
            }
            Card(page, "Animação dos botões", "Como o botão (o quadrado e o desenho dentro) reage quando a caixa abre. Vale mesmo com as animações do Windows desligadas.", Animation(settings.ButtonAnimation, v => settings.ButtonAnimation = v));
            Card(page, "Animação das cercas", "Como o fundo e o contorno da caixa que abre aparecem. Os itens dentro dela não animam.", Animation(settings.FenceAnimation, v => settings.FenceAnimation = v));
            Switch(page, "Abrir aplicativos com um clique", "Vale para todas as cercas. Desligado, são dois cliques.", settings.Fences.Append(settings.Defaults).All(f => f.SingleClick), v =>
            {
                foreach (var fence in settings.Fences.Append(settings.Defaults)) fence.SingleClick = v;
            });
            Section(page, "Posição");
            row = Switch(page, "Botões em linha", "Junta os botões numa fileira; arraste para mover todos. Desligado, cada um fica solto.", settings.IconRow, v => { settings.IconRow = v; manager.Restyle(); upright!.IsEnabled = v; monitor.IsEnabled = v && monitor.Items.Count > 1; });
            upright = Switch(page, "Linha na vertical", "Os botões em linha ficam um embaixo do outro.", settings.RowVertical, v => { settings.RowVertical = v; manager.Restyle(); });
            Switch(page, "Linha e cercas podem passar para outro monitor", "Ao arrastar até a borda, segue para o monitor ao lado. Desligado, para na borda.", settings.RowAcrossMonitors, v => settings.RowAcrossMonitors = v);
            row.IsEnabled = click.IsEnabled = settings.IconMode;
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
            Card(page, "Monitor", "Onde fica a linha de botões. Também dá para arrastar a linha até lá.", monitor);
            Section(page, "Formato");
            var style = new ComboBox { MinWidth = 180 };
            var colour = new ComboBox { MinWidth = 180 };
            bool Coloured() => settings.IconStyle is "color" or "accent";
            foreach (var (text, value) in ButtonStyle.All) style.Items.Add(new ComboBoxItem { Content = text, Tag = value, IsSelected = value == settings.IconStyle });
            style.SelectionChanged += (_, _) => { settings.IconStyle = (string)((ComboBoxItem)style.SelectedItem).Tag; colour.IsEnabled = Coloured(); manager.Restyle(); manager.Save(); };
            Card(page, "Estilo dos botões", "Vale para todos os botões.", style);
            Section(page, "Cores");
            colour.IsEnabled = Coloured();
            foreach (var (text, value) in ButtonStyle.Colours) colour.Items.Add(new ComboBoxItem { Content = text, Tag = value, IsSelected = value == settings.IconColor });
            colour.SelectionChanged += (_, _) => { settings.IconColor = (string)((ComboBoxItem)colour.SelectedItem).Tag; ButtonStyle.Forget(); manager.Restyle(); manager.Save(); };
            Card(page, "Cor dos botões coloridos", "Vale para Fundo colorido e Desenho colorido.", colour);
            var opacity = new Slider { Width = 180, Minimum = 20, Maximum = 100, StepFrequency = 5, Value = settings.IconOpacity * 100 };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(opacity, "Opacidade dos botões");
            opacity.ValueChanged += (_, e) => { settings.IconOpacity = e.NewValue / 100; manager.Repaint(); };
            Card(page, "Opacidade dos botões", "Menos, fica mais transparente; mais, fica mais aceso. Vale também para a Lixeira.", opacity);
            Section(page, "Lixeira");
            Switch(page, "Lixeira fora das cercas", "Um botão no canto inferior direito. Arraste itens até ele para excluir.", settings.TrashButton, manager.SetTrashButton);
        }

        void Fences()
        {
            var page = Page("Cercas e portais");
            Section(page, "Criar");
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            Button(bar, "Nova cerca", () => { manager.NewFence(); Fences(); });
            Button(bar, "Novo portal de pasta...", manager.NewPortal);
            Button(bar, "Atualizar lista", Fences);
            page.Children.Add(bar);
            Section(page, "Mostrar todas como");
            var all = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            Button(all, "Botões", () => { manager.SetIconMode(true); Fences(); });
            Button(all, "Caixas", () => { manager.SetIconMode(false); Fences(); });
            page.Children.Add(all);
            Section(page, "Suas cercas");
            foreach (var fence in settings.Fences.ToList())
            {
                var kind = fence.Folder is null ? $"{fence.Items.Count} itens" : "portal: " + fence.Folder;
                var edit = new Button { Content = "Propriedades" };
                edit.Click += (_, _) => manager.Properties(fence);
                var delete = new Button { Content = "Excluir" };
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
            Note(page, "Botão ou Caixa escolhe como cada cerca aparece; as que são abas seguem a cerca principal.");
            Note(page, "Excluir uma cerca não apaga arquivos: os itens vão para outra cerca. Para juntar em abas, arraste o título de uma sobre o título de outra.");
        }

        void Appearance()
        {
            var page = Page("Aparência");
            Note(page, "O que você mudar aqui vale na hora para todas as cercas e para as novas.");
            var current = new Fence();
            current.CopyStyle(settings.Fences.FirstOrDefault() ?? settings.Defaults);
            Box(page, Dialogs.Appearance(current, manager.Restyle, () => settings.Fences.Append(settings.Defaults))); // grava ao fechar a janela
            var columns = new ComboBox { MinWidth = 180, PlaceholderText = "Cada cerca tem a sua" };
            var shared = settings.Fences.Select(f => f.Columns).Distinct().ToList();
            for (var n = 0; n <= 12; n++)
                columns.Items.Add(new ComboBoxItem { Content = n == 0 ? "Automático" : n == 1 ? "1 coluna" : $"{n} colunas", Tag = n, IsSelected = shared.Count == 1 && shared[0] == n });
            columns.SelectionChanged += (_, _) => { if (columns.SelectedItem is ComboBoxItem item) manager.SetAllColumns((int)item.Tag); };
            Card(page, "Colunas de ícones em todas as cercas", "Mexe na largura de cada uma para caber esse número de colunas. Uma cerca pode ter outro número em Propriedades.", columns);
            Button? apply = null;
            apply = Act(page, "Igualar tudo", "Copia todos estes ajustes para as cercas que você mudou uma a uma.", "Aplicar a todas", () =>
            {
                apply!.Content = "Aplicado ✓";
                foreach (var fence in settings.Fences.Append(settings.Defaults)) fence.CopyStyle(current);
                manager.Restyle();
                manager.Save();
            });
        }

        void Organize()
        {
            var page = Page("Organização");
            Section(page, "Automática");
            Switch(page, "Organização inteligente", "Itens novos vão para Jogos, Lojas, Utilitários... se a cerca existir.", settings.SmartOrganize, v => settings.SmartOrganize = v);
            Switch(page, "Aprender ao arrastar", "Lembra para onde você levou cada item.", settings.LearnFromDrag, v => settings.LearnFromDrag = v);
            Act(page, "Organizar tudo agora", "Mostra uma prévia antes. Nenhum arquivo é movido.", "Ver prévia", () => Preview(manager, Organize));
            Section(page, "Suas regras");
            Note(page, "Valem antes da automática, para arquivos novos na Área de Trabalho. A primeira que combinar decide a cerca.");
            (string Text, string Value)[] types = [("Extensão (pdf, zip)", "extension"), ("Começa com", "prefix"), ("Nome contém", "name"), ("Mais antigo que (dias)", "older"), ("Mais novo que (dias)", "newer")];
            var virtualFences = settings.Fences.Where(f => f.Folder is null).ToList();
            foreach (var rule in manager.RuleList.ToList())
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                var target = virtualFences.FirstOrDefault(f => f.Id == rule.Fence || f.Title == rule.Fence)?.Title ?? rule.Fence;
                row.Children.Add(new TextBlock { Text = $"{types.FirstOrDefault(t => t.Value == rule.Type).Text} \"{rule.Value}\" → {target}", VerticalAlignment = VerticalAlignment.Center });
                Button(row, "Remover", () => { manager.RuleList.Remove(rule); SettingsStore.SaveRules(manager.RuleList); Organize(); });
                page.Children.Add(row);
            }
            Section(page, "Nova regra");
            var type = new ComboBox { Header = "Condição", Width = 200 };
            foreach (var (text, value) in types) type.Items.Add(new ComboBoxItem { Content = text, Tag = value });
            type.SelectedIndex = 0;
            var value2 = new TextBox { Header = "Valor", Width = 160 };
            var fence = new ComboBox { Header = "Vai para", Width = 200 };
            foreach (var f in virtualFences) fence.Items.Add(new ComboBoxItem { Content = f.Title, Tag = f.Id });
            fence.SelectedIndex = 0;
            page.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { type, value2, fence } });
            Button(page, "Adicionar regra", () =>
            {
                if (value2.Text.Trim().Length == 0) return;
                manager.RuleList.Add(new Rule { Type = (string)((ComboBoxItem)type.SelectedItem).Tag, Value = value2.Text.Trim(), Fence = (string)((ComboBoxItem)fence.SelectedItem).Tag });
                SettingsStore.SaveRules(manager.RuleList);
                Organize();
            });
            Button? rules = null;
            rules = Act(page, "Itens que já existem", "Aplica as regras acima a todos.", "Aplicar regras", () =>
            {
                var moved = 0;
                foreach (var item in manager.Items.Values)
                    if (Rules.Target(manager.RuleList, virtualFences, item.Key) is { } destination && !destination.Items.Contains(item.Key, StringComparer.OrdinalIgnoreCase))
                    {
                        manager.Drop([item.Key], destination);
                        moved++;
                    }
                rules!.Content = manager.RuleList.Count == 0 ? "Crie uma regra antes" : moved == 0 ? "Nada a mover" : $"Movidos: {moved} ✓";
            });
        }

        void Layouts()
        {
            var page = Page("Layouts");
            Note(page, $"O layout é guardado por resolução. Se um jogo mudar a resolução, nada é movido e tudo volta ao voltar. Resolução do layout atual: {settings.Resolution}.");
            Button? save = null;
            save = Act(page, "Salvar o layout atual", "Guarda onde está cada cerca.", "Salvar", () => { manager.SaveSnapshot(); save!.Content = "Salvo ✓"; });
            Button? restore = null;
            restore = Act(page, "Restaurar o layout salvo", "Volta as cercas e a linha de botões para onde estavam ao salvar.", "Restaurar",
                () => restore!.Content = manager.RestoreSnapshot() ? "Restaurado ✓" : "Nada salvo ainda");
        }

        void Keys()
        {
            var page = Page("Atalhos e sobre");
            void Key(string header, string current, Action<string> set)
            {
                var box = new TextBox { Text = current, Width = 220 };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, header);
                void Commit() { if (box.Text.Trim() != current) { current = box.Text.Trim(); set(current); manager.Save(); tray.RegisterHotkeys(settings); Keys(); } }
                box.LostFocus += (_, _) => Commit();
                box.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) Commit(); };
                Card(page, header, "", box);
            }
            Section(page, "Atalhos de teclado");
            Key("Busca rápida", settings.PaletteKey, v => settings.PaletteKey = v);
            Key("Peek (trazer as cercas para a frente)", settings.PeekKey, v => settings.PeekKey = v);
            Key("Modo privacidade", settings.PrivacyKey, v => settings.PrivacyKey = v);
            if (tray.FailedHotkeys.Length > 0) Note(page, "Não registrados (em uso por outro programa ou escritos errado): " + tray.FailedHotkeys);
            Note(page, "Escreva como Ctrl+Alt+Space, Ctrl+Shift+F9, Alt+Space.");
            Section(page, "Sobre");
            Note(page, "DeskFences funciona 100% no computador: sem conta e sem licença. A internet é usada só para procurar atualizações.");
        }

        var pages = new (string Name, string Glyph, Action Show)[]
        {
            ("Geral", "\uE713", General), ("Botões", "\uE739", Buttons), ("Cercas e portais", "\uF0E2", Fences), ("Aparência", "\uE790", Appearance),
            ("Organização", "\uE8CB", Organize), ("Layouts", "\uE81E", Layouts), ("Atalhos e sobre", "\uE765", Keys),
        };
        foreach (var page in pages)
            nav.MenuItems.Add(new NavigationViewItem { Content = page.Name, Tag = page.Show, Icon = new FontIcon { Glyph = page.Glyph } });
        nav.SelectionChanged += (_, e) => ((Action)((NavigationViewItem)e.SelectedItem).Tag)();
        nav.Loaded += (_, _) => nav.SelectedItem = nav.MenuItems[0]; // antes de carregar, lança "Elemento não encontrado"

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
