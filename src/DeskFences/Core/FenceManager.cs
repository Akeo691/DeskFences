using System.Runtime.InteropServices;
using DeskFences.Config;
using DeskFences.Controls;
using DeskFences.Interop;
using DeskFences.Models;
using DeskFences.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using static DeskFences.Interop.Native;
using Layout = DeskFences.Core.Layout;

namespace DeskFences.Core;

/// <summary>Dono do modelo e das janelas: todo item do desktop aparece em exatamente uma cerca virtual.</summary>
sealed class FenceManager : IDisposable
{
    public Settings Settings { get; } = SettingsStore.Load();
    public List<Rule> RuleList { get; } = SettingsStore.LoadRules();
    public Categories Categories { get; } = SettingsStore.LoadCategories();

    readonly List<FenceWindow> windows = [];
    readonly List<FileSystemWatcher> watchers = [];
    readonly Dictionary<string, FileSystemWatcher> portalWatchers = new(StringComparer.OrdinalIgnoreCase);
    readonly DispatcherQueue ui = DispatcherQueue.GetForCurrentThread();
    readonly DispatcherQueueTimer debounce;
    readonly Lasso lasso;
    readonly Dictionary<string, Fence> pending = new(StringComparer.OrdinalIgnoreCase);
    nint menuOwner;
    readonly List<IconWindow> icons = [];
    IconWindow? catcher;
    IReadOnlyList<string>? dragging;
    bool hidden, frozen, deferred, rebuilding;
    readonly DispatcherQueueTimer displayDebounce, peekTimer;

    public Dictionary<string, DesktopItem> Items { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<string>? Dragging
    {
        get => dragging;
        set
        {
            dragging = value;
            var on = value is not null;
            ui.TryEnqueue(() => Catch(on && dragging is not null)); // fora do evento de início do arraste
        }
    }
    public bool Peeking { get; private set; }
    public bool DesktopActive { get; private set; }
    public List<FenceWindow> SelectedFences => windows.Where(w => w.Selected).ToList();
    public Action ShowPalette { get; set; } = () => { };

    public FenceManager()
    {
        debounce = ui.CreateTimer();
        debounce.Interval = TimeSpan.FromMilliseconds(400);
        debounce.IsRepeating = false;
        debounce.Tick += (_, _) => Refresh();
        // Jogos mandam várias trocas de tela seguidas; reagir a cada uma recriava as janelas no meio da troca e derrubava o app.
        displayDebounce = ui.CreateTimer();
        displayDebounce.Interval = TimeSpan.FromMilliseconds(1200);
        displayDebounce.IsRepeating = false;
        displayDebounce.Tick += (_, _) => ApplyDisplayChange();

        // O Peek some sozinho depois de 6 s; apertar o atalho de novo tira antes.
        peekTimer = ui.CreateTimer();
        peekTimer.Interval = TimeSpan.FromSeconds(6);
        peekTimer.IsRepeating = false;
        peekTimer.Tick += (_, _) => { if (Peeking) TogglePeek(); };

        lasso = new Lasso(
            box => { foreach (var w in windows) w.Selected = !w.IsButton && w.Frame.Intersects(box); }, // botão não se seleciona: o arraste moveria vários
            (box, dragged) => { foreach (var w in windows) w.Selected = dragged && !w.IsButton && w.Frame.Intersects(box); })
        {
            DoubleClick = () => { if (Settings.QuickHide) ToggleHidden(); },
            MiddleClick = () => { if (Settings.MiddleClickPalette) ShowPalette(); },
            DesktopFocused = focused =>
            {
                if (focused && deferred) { deferred = false; Refresh(); }
                // Depois do Win+D o Windows deixa as cercas no alto e o bloqueio do FenceHost o impede de abaixá-las.
                if (!focused && !Peeking) LowerOthers(null);
                if (DesktopActive == focused) return;
                DesktopActive = focused;
                foreach (var w in windows) w.DesktopChanged();
            },
        };

        foreach (var folder in DesktopItems.Folders.Where(Directory.Exists))
            watchers.Add(Watch(folder, rename: true));
    }

    FileSystemWatcher Watch(string folder, bool rename)
    {
        var watcher = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
        watcher.Created += (_, _) => Changed();
        watcher.Deleted += (_, _) => Changed();
        watcher.Renamed += (_, e) => ui.TryEnqueue(() => { if (rename) Renamed(e.OldFullPath, e.FullPath); Changed(); });
        watcher.Error += (_, _) => Changed(); // buffer estourado: a releitura completa cobre
        watcher.EnableRaisingEvents = true;
        return watcher;
    }

    public void Start(nint owner)
    {
        menuOwner = owner;
        var firstRun = Settings.Fences.Count(f => f.Folder is null) == 0;
        if (firstRun) Settings.Fences.AddRange(Layout.Defaults(Areas()[0]));
        if (Settings.Resolution.Length == 0) Settings.Resolution = Resolution();
        frozen = Settings.Resolution != Resolution() && !SettingsStore.HasLayout(Resolution());
        Read();
        if (firstRun && Settings.SmartOrganize) SmartCategorizer.Apply(Settings, Plan(), Categories, Areas()[0]);
        Rebuild();
        Save();
    }

    void Changed() => ui.TryEnqueue(() => { debounce.Stop(); debounce.Start(); });

    bool Read()
    {
        var items = DesktopItems.Enumerate();
        if (items.Count == 0) return false;
        Items = items.ToDictionary(i => i.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, fence) in pending.Where(p => Items.ContainsKey(p.Key)).ToList())
        {
            Layout.Move(Settings, [key], fence);
            pending.Remove(key);
        }
        // Com o botão próprio, a Lixeira sai das cercas (volta ao desligar).
        if (Settings.TrashButton) items = items.Where(i => !i.Key.Equals(DesktopItems.RecycleBinKey, StringComparison.OrdinalIgnoreCase)).ToList();
        items = items.Where(i => !IsLoose(i.Key)).ToList();
        Layout.Assign(Settings, items, RuleList,
            item => SmartCategorizer.Learned(Settings, Categories, item.Key),
            item => Settings.SmartOrganize && SmartCategorizer.Classify(item, Categories) is { } kind ? SmartCategorizer.Find(Settings.Fences, kind, Categories) : null);
        return true;
    }

    public void Refresh(bool now = false)
    {
        // Com um jogo em tela cheia, adia tudo até a Área de Trabalho voltar ao foco.
        if (!now && SHQueryUserNotificationState(out var state) == 0 && state is 3 or 4) { deferred = true; return; }
        if (!Read()) return;
        foreach (var w in windows) w.LoadItems();
        SyncIcons();
        IconLoader.Keep(Items.Keys.Concat(windows.SelectMany(w => w.ShownKeys)));
        Save();
    }

    public IReadOnlyList<DesktopItem> ItemsOf(Fence fence) =>
        fence.Folder is { } folder
            ? PathGuard.IsProtected(folder) ? [] : DesktopItems.List(folder) // portal salvo antes da guarda
            : fence.Items.Select(k => Items.GetValueOrDefault(k)).OfType<DesktopItem>().ToList();

    public List<SmartCategorizer.Move> Plan() => SmartCategorizer.Plan(Settings, Items.Values.ToList(), RuleList, Categories);

    /// <summary>Aplica a prévia que o usuário viu.</summary>
    public void Organize(IReadOnlyList<SmartCategorizer.Move> moves)
    {
        // A prévia não é modal: só vale o que ainda valeria agora (o usuário pode ter arrastado nesse meio tempo).
        var now = Plan().Select(m => (m.Item.Key, m.Category.Kind)).ToHashSet();
        SmartCategorizer.Apply(Settings, moves.Where(m => now.Contains((m.Item.Key, m.Category.Kind))).ToList(), Categories, Areas()[0]);
        Rebuild();
        Save();
    }

    void Renamed(string from, string to)
    {
        if (Categories.Learned.Remove(Path.GetFileName(from), out var learned))
        {
            Categories.Learned[Path.GetFileName(to)] = learned;
            SettingsStore.SaveCategories(Categories);
        }
        if (Settings.Opens.Remove(from, out var opens)) Settings.Opens[to] = opens;
        for (var n = 0; n < Settings.Loose.Count; n++)
            if (Settings.Loose[n].Key.Equals(from, StringComparison.OrdinalIgnoreCase)) Settings.Loose[n] = Settings.Loose[n] with { Key = to };
        foreach (var fence in Settings.Fences)
        {
            var i = fence.Items.FindIndex(k => k.Equals(from, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) fence.Items[i] = to;
        }
    }

    public void Save()
    {
        SettingsStore.Save(Settings);
        if (!frozen && Settings.Resolution.Length > 0) SettingsStore.SaveLayout(Settings.Resolution, Snapshot());
    }

    // ---------- janelas e abas ----------

    public IReadOnlyList<Fence> Members(Fence host) =>
        [host, .. Settings.Fences.Where(f => f.TabOf == host.Id && f != host)];

    /// <summary>Recria as janelas a partir do modelo (início, abas e reinício do Explorer).</summary>
    public void Rebuild()
    {
        if (rebuilding) return; // Close() bombeia mensagens: outra troca de tela entrava aqui e mexia na lista em uso
        rebuilding = true;
        try { RebuildCore(); }
        finally { rebuilding = false; }
    }

    void RebuildCore()
    {
        var old = windows.ToList();
        windows.Clear();
        foreach (var w in old)
            try { w.Close(); }
            catch (COMException) { } // já destruída junto com o Progman antigo
        foreach (var fence in Settings.Fences)
            if (fence.TabOf is not null && !Settings.Fences.Any(f => f.Id == fence.TabOf && f.TabOf is null && f != fence))
                fence.TabOf = null; // hospedeira sumiu: volta a ser independente
        foreach (var fence in Settings.Fences.Where(f => f.TabOf is null)) windows.Add(new FenceWindow(this, fence));
        SyncIcons();
        if (hidden) SetHidden(true);
        SyncWatchers();
    }

    void SyncWatchers()
    {
        var wanted = Settings.Fences.Select(f => f.Folder).OfType<string>().Where(f => Directory.Exists(f) && !PathGuard.IsProtected(f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var gone in portalWatchers.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            portalWatchers[gone].Dispose();
            portalWatchers.Remove(gone);
        }
        foreach (var folder in wanted.Where(f => !portalWatchers.ContainsKey(f)))
            portalWatchers[folder] = Watch(folder, rename: false);
    }

    // Guardado: um arraste consultava os monitores dezenas de vezes a cada movimento do mouse.
    static IReadOnlyList<Box> lastAreas = [];
    static long areasAt = -1000;

    public static IReadOnlyList<Box> Areas()
    {
        if (Environment.TickCount64 - areasAt < 1000) return lastAreas; // o aviso do Windows pode chegar antes da lista mudar
        var all = DisplayArea.FindAll();
        var areas = new List<Box>();
        // foreach nesta coleção lança InvalidCast no Windows App SDK; usar índice.
        for (var i = 0; i < all.Count; i++)
        {
            var area = all[i];
            var r = area.WorkArea; // já vem em coordenadas da tela
            var box = new Box(r.X, r.Y, r.Width, r.Height);
            if (area.IsPrimary) areas.Insert(0, box);
            else areas.Add(box);
        }
        // Durante troca de resolução ou monitor desligado a lista pode vir vazia: quem chama usa areas[0].
        if (areas.Count > 0) (lastAreas, areasAt) = (areas, Environment.TickCount64);
        else if (lastAreas.Count == 0) return [new(0, 0, GetSystemMetrics(0), GetSystemMetrics(1))];
        return lastAreas;
    }

    /// <summary>Se a cerca passa das telas atuais, traz para dentro (sem gravar).</summary>
    public Box Visible(Box box) => Layout.Clamp(box, Areas());

    /// <summary>Onde um arrasto que começa em from pode ir: todos os monitores se a opção estiver ligada, senão só o monitor de onde saiu.</summary>
    public IReadOnlyList<Box> DragAreas(Box from)
    {
        var areas = Areas();
        if (Settings.RowAcrossMonitors || areas.Count < 2) return areas;
        var home = areas.Where(a => a.Intersects(from)).OrderByDescending(a => (long)Math.Max(0, Math.Min(a.Right, from.Right) - Math.Max(a.X, from.X)) * Math.Max(0, Math.Min(a.Bottom, from.Bottom) - Math.Max(a.Y, from.Y))).Cast<Box?>().FirstOrDefault();
        return home is { } h ? [h] : areas;
    }

    public IReadOnlyList<Box> Boxes(IReadOnlyCollection<FenceWindow> except) =>
        windows.Where(w => !except.Contains(w)).Select(w => w.Frame).ToList();

    Fence Create(string title, string? folder)
    {
        var area = Areas()[0];
        var offset = windows.Count % 8 * 30;
        var fence = new Fence { Title = title, Folder = folder, X = area.X + 120 + offset, Y = area.Y + 120 + offset };
        fence.CopyStyle(Settings.Defaults);
        Settings.Fences.Add(fence);
        windows.Add(new FenceWindow(this, fence));
        SyncWatchers();
        Save();
        return fence;
    }

    public void NewFence() => Create("Nova cerca", null);

    // Fora do evento XAML que chamou: o diálogo tem o próprio laço de mensagens.
    public void NewPortal() => ui.TryEnqueue(() =>
    {
        var owner = Dialogs.Show("Novo portal de pasta", new Microsoft.UI.Xaml.Controls.TextBlock { Text = "Escolha a pasta que o portal vai mostrar.", Margin = new(20) }, 520, 420);
        try
        {
            if (FolderDialog.Pick(WinRT.Interop.WindowNative.GetWindowHandle(owner)) is not { Length: > 0 } folder) return;
            if (PathGuard.IsProtected(folder))
                Dialogs.Show("Pasta protegida", new Microsoft.UI.Xaml.Controls.TextBlock
                {
                    Text = "Esta é uma pasta do sistema (Windows, Arquivos de Programas, ProgramData, a raiz de um disco ou um compartilhamento administrativo como C$). Por segurança, ela não pode virar portal.",
                    TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap, Margin = new(20),
                }, 480, 220);
            else Create(Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } name ? name : folder, folder);
        }
        catch (COMException) { } // pasta sem caminho no disco
        finally { owner.Close(); }
    });

    public void Delete(Fence fence)
    {
        if (fence.Folder is null && Settings.Fences.Count(f => f.Folder is null) == 1) return; // os itens precisam de um lugar
        var tabs = Members(fence).Skip(1).ToList();
        if (tabs.Count > 0) // a primeira aba assume a janela
        {
            var host = tabs[0];
            (host.TabOf, host.X, host.Y, host.Width, host.Height) = (null, fence.X, fence.Y, fence.Width, fence.Height);
            foreach (var other in tabs.Skip(1)) other.TabOf = host.Id;
        }
        Settings.Fences.Remove(fence);
        Settings.Fences.FirstOrDefault(f => f.Folder is null)?.Items.AddRange(fence.Items);
        Rebuild();
        Save();
    }

    public void Join(Fence source, Fence host)
    {
        if (source == host) return;
        foreach (var member in Members(source)) member.TabOf = host.Id;
        host.ActiveTab = source.Id;
        ui.TryEnqueue(() => { Rebuild(); Save(); });
    }

    public void Detach(Fence tab, int x, int y)
    {
        var host = Settings.Fences.FirstOrDefault(f => f.Id == tab.TabOf);
        if (host is null) return;
        (tab.TabOf, tab.X, tab.Y, tab.Width, tab.Height) = (null, x, y, host.Width, host.Height);
        host.ActiveTab = null;
        ui.TryEnqueue(() => { Rebuild(); Save(); });
    }

    /// <summary>Janela cujo cabeçalho está sob o ponto, para juntar em abas.</summary>
    public FenceWindow? HeaderAt(POINT p, FenceWindow except) =>
        windows.FirstOrDefault(w => w != except && w.HeaderContains(p));

    public void ShowFenceMenu(FenceWindow window)
    {
        var fence = window.Tab;
        var others = windows.Where(w => w != window).Select(w => w.Data).ToList();
        var entries = new List<(string?, bool)>
        {
            ("Renomear", false), (IsButton(window.Data) ? null : "Recolher", window.Data.RolledUp), ("Privacidade sempre nesta cerca", fence.AlwaysPrivate), ("Propriedades...", false), (null, false),
            ("Nova cerca", false), ("Novo portal de pasta...", false), ("Excluir", false),
            (fence == window.Data ? null : "Separar esta aba", false), ("Mostrar como botão", IsButton(window.Data)), (Settings.IconMode ? "Manter botões juntos" : null, Settings.IconRow), (fence.Folder is null ? "Ordenar por..." : null, false), (null, false),
        };
        var first = entries.Count;
        entries.AddRange(others.Select(o => ((string?)$"Juntar como aba em \"{o.Title}\"", false)));
        var chosen = PopupMenu.Show(menuOwner, entries.ToArray());
        if (chosen == 0) Dialogs.Ask("Nome da cerca", fence.Title, text => { fence.Title = text; window.ApplyStyle(); Save(); });
        else if (chosen == 1) { window.ToggleRollUp(); Save(); }
        else if (chosen == 2) { fence.AlwaysPrivate = !fence.AlwaysPrivate; Restyle(); Save(); }
        else if (chosen == 3) Properties(fence);
        else if (chosen == 5) NewFence();
        else if (chosen == 6) NewPortal();
        else if (chosen == 7) Delete(fence);
        else if (chosen == 8) Detach(fence, window.Data.X + 40, window.Data.Y + 40);
        else if (chosen == 9) SetButton(window.Data, !IsButton(window.Data));
        else if (chosen == 10) SetIconRow(!Settings.IconRow);
        else if (chosen == 11) Sort(fence);
        else if (chosen >= first) Join(window.Data, others[chosen - first]);
    }

    public void CloseOthers(FenceWindow top) { foreach (var w in windows) if (w != top) w.ForceClose(); }

    public void CloseOutside()
    {
        foreach (var w in windows) w.CloseIfOutside();
    }

    static readonly (string? Text, bool Checked)[] SortModes =
        [("Nome (A a Z)", false), ("Nome (Z a A)", false), ("Mais recentes primeiro", false), ("Mais antigos primeiro", false), ("Tipo de arquivo", false), ("Mais usados", false)];

    /// <summary>Ordena uma vez; depois dá para arrastar de novo.</summary>
    void Sort(Fence fence)
    {
        var mode = PopupMenu.Show(menuOwner, SortModes);
        if (mode < 0) return;
        fence.Items = Layout.Sort(fence.Items, mode, k => Items.GetValueOrDefault(k)?.Name ?? k, Directory.Exists, File.GetLastWriteTimeUtc, k => Settings.Opens.GetValueOrDefault(k));
        foreach (var w in windows) w.LoadItems();
        Save();
    }

    public void LowerOthers(FenceWindow? top)
    {
        if (Peeking) return; // descer tiraria o "sempre no topo" do Peek
        foreach (var w in icons) FenceHost.Lower(w.Hwnd);
        foreach (var w in windows.Where(w => w != top)) FenceHost.Lower(w.Hwnd);
        if (catcher is not null && dragging is not null) FenceHost.Lower(catcher.Hwnd);
    }

    public void Properties(Fence fence) => Dialogs.Properties(fence, Restyle, Save, SetColumns);

    /// <summary>Fixa as colunas de ícones da cerca (0 = automático, pela largura).</summary>
    void SetColumns(Fence fence, int columns)
    {
        fence.Columns = columns;
        foreach (var w in windows.Where(w => Members(w.Data).Contains(fence))) w.ApplyStyle();
        Save();
    }

    /// <summary>As mesmas colunas em todas as cercas.</summary>
    public void SetAllColumns(int columns)
    {
        foreach (var fence in Settings.Fences) fence.Columns = columns;
        foreach (var w in windows) w.ApplyStyle();
        Save();
    }

    public bool IsButton(Fence host) => Settings.IconMode && !host.AsBox;

    /// <summary>Liga ou desliga os botões em todas as cercas.</summary>
    public void SetIconMode(bool value)
    {
        Settings.IconMode = value;
        foreach (var fence in Settings.Fences) fence.AsBox = false;
        Restyle();
        Save();
    }

    /// <summary>Botões sempre juntos, ou cada um onde foi deixado.</summary>
    public void SetIconRow(bool value)
    {
        Settings.IconRow = value;
        Restyle();
        Save();
    }

    /// <summary>Botão ou caixa para uma cerca só.</summary>
    public void SetButton(Fence host, bool value)
    {
        if (value && !Settings.IconMode) // o primeiro botão: as outras continuam caixas
        {
            Settings.IconMode = true;
            foreach (var fence in Settings.Fences) fence.AsBox = true;
        }
        host.AsBox = !value;
        Restyle();
        Save();
    }

    /// <summary>Canto onde a linha de botões começa, sempre dentro da tela.</summary>
    public Box RowOrigin(int length, int side)
    {
        var first = Areas()[0];
        var (w, h) = Settings.RowVertical ? (side, length) : (length, side);
        return Layout.Clamp(new(Settings.RowX ?? first.X + 8, Settings.RowY ?? first.Y + 8, w, h), Areas());
    }

    public void MoveRow(Box to, bool settle = false, bool free = false)
    {
        var areas = Areas();
        // Sem a opção ligada, a linha não passa para o monitor ao lado (grudava na borda e, forçando, passava).
        var allowed = free || Settings.RowAcrossMonitors || areas.Count < 2 ? areas : [areas[RowMonitor]];
        var box = Layout.Clamp(Layout.SnapMove(to, [], allowed, grid: false), allowed);
        (Settings.RowX, Settings.RowY) = (box.X, box.Y);
        FenceWindow.FollowAll(windows, settle);
    }

    /// <summary>Ao soltar a linha: cada botão volta ao lugar exato dentro da janela.</summary>
    public void SettleRow() => FenceWindow.FollowAll(windows, settle: true);

    public void RealignRow() { foreach (var w in windows) w.Realign(); }

    public void HoverAt(int x, int y) { foreach (var w in windows) w.HoverAt(x, y); }

    /// <summary>Em que monitor (índice de Areas) está o começo da linha de botões.</summary>
    public int RowMonitor
    {
        get
        {
            var areas = Areas();
            var origin = RowOrigin(1, 1);
            for (var i = 0; i < areas.Count; i++)
                if (areas[i].Intersects(origin)) return i;
            return 0;
        }
    }

    /// <summary>Leva a linha para outro monitor, na mesma distância do canto.</summary>
    public void RowToMonitor(int index)
    {
        var areas = Areas();
        var origin = RowOrigin(1, 1);
        var from = areas[RowMonitor];
        MoveRow(new(areas[index].X + origin.X - from.X, areas[index].Y + origin.Y - from.Y, 1, 1), settle: true, free: true);
        Save();
    }

    /// <summary>Só as cores e a opacidade, sem refazer os itens (o controle deslizante chama a cada passo).</summary>
    public void Repaint()
    {
        foreach (var w in windows) w.ApplyColors();
        foreach (var w in icons) w.Paint();
    }

    public void Restyle()
    {
        foreach (var w in windows) w.ApplyStyle();
        foreach (var w in icons) w.Paint();
    }

    // ---------- ocultar, Peek, privacidade ----------

    public bool Hidden => hidden;
    public void ToggleHidden() => SetHidden(!hidden);

    void SetHidden(bool value)
    {
        hidden = value;
        foreach (var w in windows) ShowWindow(w.Hwnd, value ? SW_HIDE : 8); // SHOWNA
        foreach (var w in icons) ShowWindow(w.Hwnd, value ? SW_HIDE : 8);
    }

    public void TogglePeek()
    {
        Peeking = !Peeking;
        if (Peeking) peekTimer.Start(); else peekTimer.Stop();
        if (Peeking && hidden) SetHidden(false);
        FenceHost.AllowRaise = true;
        foreach (var w in windows)
        {
            const uint flags = 0x13; // NOSIZE | NOMOVE | NOACTIVATE
            if (Peeking) SetWindowPos(w.Hwnd, -1, 0, 0, 0, 0, flags);
            else
            {
                SetWindowPos(w.Hwnd, -2, 0, 0, 0, 0, flags);
                SetWindowPos(w.Hwnd, HWND_BOTTOM, 0, 0, 0, 0, flags);
            }
        }
        foreach (var w in icons)
        {
            SetWindowPos(w.Hwnd, Peeking ? -1 : -2, 0, 0, 0, 0, 0x13);
            if (!Peeking) SetWindowPos(w.Hwnd, HWND_BOTTOM, 0, 0, 0, 0, 0x13);
        }
        FenceHost.AllowRaise = false;
        foreach (var w in windows) w.DesktopChanged();
    }

    public void TogglePrivacy()
    {
        Settings.Privacy = !Settings.Privacy;
        Restyle();
        Save();
    }

    // ---------- layouts ----------

    static string Resolution() => $"{GetSystemMetrics(0)}x{GetSystemMetrics(1)}";

    const string RowId = "row"; // ids de cerca são hexadecimais: não colide

    List<Placement> Snapshot()
    {
        var row = RowOrigin(1, 1);
        return Settings.Fences.Select(f => new Placement(f.Id, f.X, f.Y, f.Width, f.Height, f.TabOf, f.RolledUp))
            .Append(new(RowId, row.X, row.Y, 0, 0, null, false)).ToList();
    }

    bool Apply(List<Placement> layout)
    {
        foreach (var p in layout)
            if (p.Id == RowId) (Settings.RowX, Settings.RowY) = (p.X, p.Y);
            else if (Settings.Fences.FirstOrDefault(f => f.Id == p.Id) is { } fence)
                (fence.X, fence.Y, fence.Width, fence.Height, fence.TabOf, fence.RolledUp) = (p.X, p.Y, p.Width, p.Height, p.TabOf, p.RolledUp);
        return layout.Count > 0;
    }

    /// <summary>Snapshot manual da resolução atual (separado do layout automático).</summary>
    public void SaveSnapshot() => SettingsStore.SaveLayout(Resolution() + "_snapshot", Snapshot());

    public bool RestoreSnapshot()
    {
        var saved = SettingsStore.LoadLayout(Resolution() + "_snapshot");
        if (saved.Count == 0) return false;
        SettingsStore.SaveLayout(Resolution() + "_antes", Snapshot()); // para desfazer à mão
        Apply(saved);
        Rebuild();
        Save();
        return true;
    }

    /// <summary>
    /// Resolução nova sem layout conhecido (ex.: jogo em 4:3): congela, sem mover nem gravar.
    /// Ao voltar, ou em resolução já conhecida, reaplica o layout exato.
    /// </summary>
    public void DisplayChanged()
    {
        areasAt = -1000;
        displayDebounce.Stop();
        displayDebounce.Start();
    }

    void ApplyDisplayChange()
    {
        areasAt = -1000;
        var now = Resolution();
        if (now != Settings.Resolution && !SettingsStore.HasLayout(now)) { frozen = true; foreach (var w in windows) w.Reposition(); return; }
        frozen = false;
        if (now != Settings.Resolution && Apply(SettingsStore.LoadLayout(now))) Settings.Resolution = now;
        Rebuild();
    }

    /// <summary>A área útil mudou (barra de tarefas): traz para dentro sem gravar; ao voltar, a posição salva reaparece.</summary>
    public void WorkAreaChanged()
    {
        areasAt = -1000;
        foreach (var w in windows) w.Reposition();
    }

    public void Moved()
    {
        // Arrastar uma cerca é o usuário na Área de Trabalho: a resolução atual passa a valer.
        if (frozen) (Settings.Resolution, frozen) = (Resolution(), false);
        Save();
    }

    // ---------- fora das cercas: Lixeira e itens soltos ----------

    public void SetTrashButton(bool value)
    {
        Settings.TrashButton = value;
        Save();
        Refresh(now: true);
    }

    public void OpenTrash(nint hwnd) => Shell.Open(DesktopItems.RecycleBinKey, hwnd);

    public void TrashMenu() => ShellMenu.Show(menuOwner, [DesktopItems.RecycleBinKey]); // abrir, esvaziar

    public void Trash(IReadOnlyList<string> keys)
    {
        var files = PathGuard.Recyclable(keys);
        if (files.Count > 0) Shell.Recycle(menuOwner, files); // vai para a Lixeira, dá para restaurar
    }

    bool IsLoose(string key) => Settings.Loose.Any(l => l.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Deixa os itens soltos a partir do ponto (tela).</summary>
    public void Loosen(IReadOnlyList<string> keys, int x, int y)
    {
        foreach (var (key, i) in keys.Where(Items.ContainsKey).Select((k, i) => (k, i)))
        {
            Settings.Loose.RemoveAll(l => l.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
            Settings.Loose.Add(new(key, x - 40 + i * 90, y - 40));
        }
        Refresh();
        SyncIcons();
    }

    void Keep(string key)
    {
        Settings.Loose.RemoveAll(l => l.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        Refresh(); // sem estar solto, Assign o devolve a uma cerca
        SyncIcons();
    }

    /// <summary>Ícone solto largado: na Lixeira, numa cerca, ou só mudou de lugar.</summary>
    public void Released(string key, int x, int y, int left, int top)
    {
        bool Has(Box b) => x >= b.X && x < b.Right && y >= b.Y && y < b.Bottom;
        if (icons.Any(w => w.Key.Length == 0 && Has(w.Frame))) { Trash([key]); SyncIcons(); return; }
        if (windows.FirstOrDefault(w => Has(w.Frame)) is { Tab.Folder: null } fence)
        {
            var target = fence.Tab;
            Keep(key);
            Drop([key], target, learn: true);
            return;
        }
        var i = Settings.Loose.FindIndex(l => l.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) Settings.Loose[i] = new(key, left, top);
        Save();
    }

    public void LooseMenu(string key)
    {
        switch (PopupMenu.Show(menuOwner, ("Abrir", false), ("Voltar para a cerca", false), ("Mais opções...", false)))
        {
            case 0: Open(key, menuOwner); break;
            case 1: Keep(key); break;
            case 2 when !PathGuard.IsProtected(key): ShellMenu.Show(menuOwner, [key]); break;
        }
    }

    void SyncIcons()
    {
        if (Items.Count > 0) Settings.Loose.RemoveAll(l => !Items.ContainsKey(l.Key)); // apagado ou renomeado fora
        var wanted = Settings.Loose.Select(l => l.Key).ToList();
        if (Settings.TrashButton) wanted.Add("");
        foreach (var gone in icons.Where(w => !wanted.Contains(w.Key, StringComparer.OrdinalIgnoreCase)).ToList())
        {
            icons.Remove(gone);
            try { gone.Close(); } catch (COMException) { }
        }
        foreach (var key in wanted)
            if (icons.FirstOrDefault(w => w.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) is { } there) there.Place();
            else icons.Add(new IconWindow(this, key.Length == 0 ? IconWindow.Kind.Trash : IconWindow.Kind.Loose, key));
        if (hidden) SetHidden(true);
    }

    // Durante o arraste de itens, uma camada quase invisível sobre o papel de parede (abaixo das cercas) recebe o que for largado.
    void Catch(bool on)
    {
        if (on)
        {
            catcher ??= new IconWindow(this, IconWindow.Kind.Catcher);
            catcher.Place();
            ShowWindow(catcher.Hwnd, 8); // SHOWNA
            FenceHost.Lower(catcher.Hwnd);
            Punch(catcher);
        }
        else if (catcher is not null) ShowWindow(catcher.Hwnd, SW_HIDE);
    }

    // A camada não pode cobrir cercas nem ícones (a ordem das janelas não garante isso): recorta cada um dela.
    void Punch(IconWindow layer)
    {
        var all = layer.Frame;
        var region = CreateRectRgn(0, 0, all.W, all.H);
        foreach (var b in windows.Select(w => w.Frame).Concat(icons.Select(w => w.Frame)))
        {
            var hole = CreateRectRgn(b.X - all.X, b.Y - all.Y, b.Right - all.X, b.Bottom - all.Y);
            CombineRgn(region, region, hole, 4); // RGN_DIFF
            DeleteObject(hole);
        }
        SetWindowRgn(layer.Hwnd, region, true); // o Windows passa a ser dono da região
    }

    [System.Runtime.InteropServices.DllImport("gdi32")] static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [System.Runtime.InteropServices.DllImport("gdi32")] static extern int CombineRgn(nint to, nint a, nint b, int mode);
    [System.Runtime.InteropServices.DllImport("gdi32")] static extern bool DeleteObject(nint handle);
    [System.Runtime.InteropServices.DllImport("user32")] static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);

    // ---------- itens ----------

    public void Open(string key, nint hwnd)
    {
        if (Peeking) TogglePeek();
        Settings.Opens[key] = Settings.Opens.GetValueOrDefault(key) + 1;
        Save();
        Shell.Open(key, hwnd);
    }

    public void ShowItemMenu(IReadOnlyList<string> keys, Fence fence)
    {
        if (keys.Any(PathGuard.IsProtected)) return; // item de pasta do sistema: só abrir
        if (ShellMenu.Show(menuOwner, keys) && ItemsOf(fence).FirstOrDefault(i => i.Key.Equals(keys[0], StringComparison.OrdinalIgnoreCase)) is { } item
            && (File.Exists(item.Key) || Directory.Exists(item.Key)))
        {
            // O nome exibido pode esconder a extensão (.lnk): ela é mantida.
            var file = Path.GetFileName(item.Key);
            var extension = file.StartsWith(item.Name, StringComparison.OrdinalIgnoreCase) ? file[item.Name.Length..] : "";
            Dialogs.Ask("Novo nome", item.Name, text =>
            {
                var renamed = Path.Combine(Path.GetDirectoryName(item.Key)!, text + extension);
                if (text.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !PathGuard.IsProtected(item.Key) && !PathGuard.IsProtected(renamed))
                    Shell.Rename(menuOwner, item.Key, renamed);
            });
        }
        Changed(); // Lixeira e itens virtuais não avisam o FileSystemWatcher
    }

    /// <summary>Soltar numa cerca: entre virtuais só muda a config; portais e itens de fora passam pelo Shell.</summary>
    public void Drop(IReadOnlyList<string> paths, Fence target, bool learn = false, string? before = null)
    {
        // O Shell nunca grava em pasta do sistema nem move algo de lá (mover entre cercas virtuais só muda a config).
        if (target.Folder is { } folder)
        {
            if (PathGuard.IsProtected(folder)) return;
            var outside = paths.Where(p => !p.StartsWith("::", StringComparison.Ordinal) && !PathGuard.IsProtected(p) &&
                !string.Equals(Path.GetDirectoryName(p), folder, StringComparison.OrdinalIgnoreCase)).ToList();
            if (outside.Count > 0) Shell.DropOn(folder, outside);
        }
        else
        {
            var here = paths.Where(Items.ContainsKey).ToList();
            if (Settings.Loose.RemoveAll(l => here.Contains(l.Key, StringComparer.OrdinalIgnoreCase)) > 0) SyncIcons();
            if (here.Count > 0)
            {
                // Só o arraste do usuário ensina (não as regras nem a organização automática).
                var taught = here.Where(k => learn && Settings.LearnFromDrag && !k.StartsWith("::", StringComparison.Ordinal) && !target.Items.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList();
                foreach (var key in taught) Categories.Learned[Path.GetFileName(key)] = target.Id;
                if (taught.Count > 0) SettingsStore.SaveCategories(Categories);
                Layout.Move(Settings, here, target, before);
                foreach (var w in windows) w.LoadItems();
                Save();
            }
            var outside = paths.Except(here).Where(p => !PathGuard.IsProtected(p)).ToList();
            if (outside.Count == 0) return;
            foreach (var path in outside)
                pending[Path.Combine(DesktopItems.Folders[0], Path.GetFileName(path))] = target;
            Shell.DropOn(null, outside);
        }
        Changed();
    }

    public void Dispose()
    {
        lasso.Dispose();
        foreach (var w in watchers.Concat(portalWatchers.Values)) w.Dispose();
    }

    [DllImport("user32")] static extern int GetSystemMetrics(int index);
    [DllImport("shell32")] static extern int SHQueryUserNotificationState(out int state);
}
