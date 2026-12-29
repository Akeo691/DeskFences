using DeskFences.Config;
using DeskFences.Models;
using DeskFences.Services;

namespace DeskFences.Core;

/// <summary>--selftest: confere encaixe e a distribuição dos itens reais do desktop. Não grava configuração.</summary>
static class SelfTest
{
    [System.Runtime.InteropServices.DllImport("user32")] static extern int GetGuiResources(nint process, int flags);

    [System.Runtime.InteropServices.DllImport("user32", EntryPoint = "MonitorFromPoint")] static extern nint Monitor(long point, uint flags);
    static bool MonitorFromPoint(int x, int y) => Monitor((uint)x | ((long)y << 32), 0) != 0;

    [System.Runtime.InteropServices.DllImport("shell32", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern uint DragQueryFile(nint drop, uint index, System.Text.StringBuilder file, int size);
    [System.Runtime.InteropServices.DllImport("ole32")] static extern void ReleaseStgMedium(ref System.Runtime.InteropServices.ComTypes.STGMEDIUM medium);

    [System.Runtime.InteropServices.DllImport("user32")] static extern int GetWindowThreadProcessId(nint hwnd, out int pid);
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool IsIconic(nint hwnd);
    [System.Runtime.InteropServices.DllImport("kernel32", CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "GetShortPathNameW")] static extern uint GetShortPathName(string path, System.Text.StringBuilder shortPath, int size);

    public static int Run()
    {
        var log = new List<string>();
        var failed = false;
        void Check(bool ok, string name) { log.Add($"{(ok ? "ok" : "FALHOU")}: {name}"); failed |= !ok; }

        Box[] areas = [new(0, 0, 1920, 1032), new(-1920, 0, 1920, 1032)];
        Check(Layout.SnapMove(new(5, 13, 300, 200), [], areas) is { X: 8, Y: 8 }, "encaixe na borda do monitor");
        Check(Layout.SnapMove(new(-1915, 500, 300, 200), [], areas).X == -1912, "encaixe no monitor com x negativo");
        Check(Layout.SnapMove(new(410, 103, 300, 200), [new(100, 100, 300, 200)], areas) is { X: 408, Y: 100 }, "encaixe em outra cerca");
        Check(Layout.SnapResize(new(100, 100, 300, 200), -900, 0, 4, 160, 80, [], areas).W == 160, "largura mínima");

        var order = new Settings { Fences = [new Fence { Items = ["a", "b", "c"] }] };
        Layout.Move(order, ["c"], order.Fences[0], "a");
        Check(string.Join("", order.Fences[0].Items) == "cab", "arrastar muda a ordem dentro da cerca");
        Check(string.Join("", Layout.Sort(["b", "c", "a"], 1, k => k, k => k == "a", _ => default)) == "acb", "ordenar de Z a A com pastas primeiro");
        Check(string.Join("", Layout.Sort(["a", "b", "c"], 5, k => k, _ => false, _ => default, k => k == "c" ? 3 : 0)) == "cab", "mais usados primeiro, empate por nome");
        var feed = """{"tag_name":"v1.2.0","assets":[{"name":"DeskFences-win-x64.zip","digest":"sha256:ab","size":10,"browser_download_url":"https://github.com/x/y.zip"}]}""";
        Check(Services.Updater.Parse(feed, new(1, 0, 0)) is { Sha256: "ab", Size: 10 } && Services.Updater.Parse(feed, new(1, 2, 0)) is null
            && Services.Updater.Parse(feed.Replace("sha256:ab", ""), new(1, 0, 0)) is null, "atualização: só versão mais nova e com SHA-256");
        Check(Layout.RowSlot(new(8, 8, 0, 0), 2, 64, 4, false) == new Box(144, 8, 64, 64)
            && Layout.RowSlot(new(8, 8, 0, 0), 2, 64, 4, true) == new Box(8, 144, 64, 64), "botões em linha, deitada e em pé");
        var screen = new Box(0, 0, 1920, 1040);
        var panels = new[] { (new Box(8, 8, 64, 64), false, 2), (new Box(900, 968, 64, 64), false, 8), (new Box(8, 500, 64, 64), true, 1), (new Box(1848, 900, 64, 64), true, 4), (new Box(928, 488, 64, 64), false, 2) };
        Check(panels.All(p => Layout.RowPanel(p.Item1, screen, 600, 900, p.Item2) is var (w, strip) && strip == p.Item3
            && w.X <= p.Item1.X && w.Right >= p.Item1.Right && w.Y <= p.Item1.Y && w.Bottom >= p.Item1.Bottom
            && w.X >= 0 && w.Y >= 0 && w.Right <= screen.Right && w.Bottom <= screen.Bottom), "cerca aberta da linha cabe na tela e cobre o botão");
        Check(Layout.Clamp(new(1700, 900, 360, 280), [new(0, 0, 1440, 1032)]) is { X: 1080, Y: 752, W: 360, H: 280 }, "cerca fora da tela volta para dentro");
        Check(Layout.Clamp(new(-100, 100, 360, 280), areas) is { X: -100 }, "cerca entre dois monitores fica onde está");
        Check(Layout.ContentHeight(16, 390, 48, 8, false) == 4 * 96 + 8 && Layout.ContentHeight(13, 570, 48, 8, false) == 3 * 96 + 8
            && Layout.ContentHeight(0, 390, 48, 8, false) == 96 + 8 && Layout.ContentHeight(3, 390, 48, 8, true) == 3 * 30 + 8, "altura automática pela quantidade de ícones");
        Box wide = new(1500, 100, 360, 280);
        Box[] narrow = [new(0, 0, 1440, 1032)], fullHd = [new(0, 0, 1920, 1032)];
        var squeezed = Layout.Clamp(wide, narrow);
        Check(squeezed == wide with { X = 1080 } && Layout.Clamp(squeezed, narrow) == squeezed && Layout.Clamp(wide, fullHd) == wide,
            "1920 -> 1440 traz para dentro, sem mudar de novo, e na volta a posição salva fica igual");
        Check(Layout.Clamp(new(100, 10, 300, 200), [new(0, 40, 1920, 1040)]) is { Y: 40 } && Layout.Clamp(new(0, 100, 300, 200), [new(48, 0, 1872, 1080)]) is { X: 48 }
            && Layout.Clamp(new(100, 1000, 300, 280), narrow) is { Y: 752 }, "título sob a barra de tarefas (em cima, à esquerda, embaixo) volta");
        Check(Layout.Clamp(new(0, 0, 2000, 1200), narrow) == narrow[0] && Layout.Clamp(wide, []) == wide, "cerca maior que a tela encolhe; sem monitor não mexe");

        var items = DesktopItems.Enumerate();
        var settings = new Settings { Fences = Layout.Defaults(areas[0]) };
        settings.Fences[0].Items.Add(@"C:\nao\existe");
        Layout.Assign(settings, items);
        var shown = settings.Fences.SelectMany(f => f.Items).ToList();
        Check(items.Count > 0 && shown.Count == items.Count && shown.Distinct(StringComparer.OrdinalIgnoreCase).Count() == items.Count,
            $"todos os {items.Count} itens do desktop em exatamente uma cerca ({string.Join(", ", settings.Fences.Select(f => f.Title + "=" + f.Items.Count))})");
        Check(items.Any(i => i.Key.Contains("645FF040", StringComparison.OrdinalIgnoreCase)), "Lixeira incluída");
        var icon = IconLoader.Extract(items[0].Key, 48, false);
        Check(icon is { Pixels.Length: > 0 }, "extração de ícone");
        // Alfa pré-multiplicado: nenhum canal acima do alfa (48 sem selos; 64 com selos usa a lista de 256 px).
        // 20 (lista) e 60/72 (escala alta) saem de um tamanho nativo maior, reduzidos aqui.
        var straight = items.SelectMany(i => new[] { (i.Key, 48, IconLoader.Extract(i.Key, 48, false)), (i.Key, 64, IconLoader.Extract(i.Key, 64, true)),
                (i.Key, 20, IconLoader.Extract(i.Key, 20, true)), (i.Key, 60, IconLoader.Extract(i.Key, 60, false)), (i.Key, 72, IconLoader.Extract(i.Key, 72, true)) })
            .Where(e => e.Item3 is { } p && (Math.Max(p.Width, p.Height) > e.Item2 || Enumerable.Range(0, p.Pixels.Length / 4).Any(j => Math.Max(p.Pixels[j * 4], Math.Max(p.Pixels[j * 4 + 1], p.Pixels[j * 4 + 2])) > p.Pixels[j * 4 + 3])))
            .Select(e => $"{Path.GetFileName(e.Key)}@{e.Item2}").Distinct().ToList();
        Check(straight.Count == 0, $"ícones pré-multiplicados e no tamanho pedido (20/48/60/64/72) em todos os {items.Count} itens{(straight.Count > 0 ? " (errados: " + string.Join(", ", straight) + ")" : "")}");
        // Redução: cor lisa continua lisa, e nenhum canal passa do alfa.
        var flat = new IconPixels(24, 24, Enumerable.Range(0, 24 * 24 * 4).Select(j => (byte)(j % 4 == 3 ? 200 : 120)).ToArray());
        var small = IconLoader.Resize(flat, 20, 20);
        var gradient = new IconPixels(256, 256, Enumerable.Range(0, 256 * 256 * 4).Select(j => (byte)(j % 4 == 3 ? j / 4 % 256 : j / 4 % 256 / 2)).ToArray());
        var down = IconLoader.Resize(gradient, 72, 72);
        Check(small is { Width: 20, Height: 20 } && small.Pixels.Select((b, j) => b == (j % 4 == 3 ? 200 : 120)).All(ok => ok)
            && Enumerable.Range(0, 72 * 72).All(j => down.Pixels[j * 4] <= down.Pixels[j * 4 + 3]), "redução por média de área (24 -> 20 lisa, 256 -> 72 sem canal acima do alfa)");

        // COM do Shell usado pelo botão direito e pelo arrastar (nada é executado).
        void Com(string name, Func<bool> test)
        {
            try { Check(test(), name); }
            catch (Exception e) { Check(false, $"{name}: {e.GetType().Name} {e.Message}"); }
        }
        var user = items.First(i => i.Key.StartsWith(DesktopItems.Folders[0], StringComparison.OrdinalIgnoreCase)).Key;
        var common = items.FirstOrDefault(i => i.Key.StartsWith(DesktopItems.Folders[1], StringComparison.OrdinalIgnoreCase))?.Key;
        var bin = items.First(i => i.Key.StartsWith("::", StringComparison.Ordinal)).Key;
        string[][] selections = common is null ? [[user], [bin]] : [[user], [common], [bin], [user, common], [user, bin]];
        foreach (var keys in selections)
        {
            var label = string.Join(" + ", keys.Select(k => k == user ? "usuário" : k == common ? "público" : "virtual"));
            Com($"menu de contexto ({label})", () =>
            {
                var menu = Interop.Native.CreatePopupMenu();
                var context = Interop.Shell.Menu(keys, 0);
                var added = context.QueryContextMenu(menu, 0, 1, 0x7FFF, 0);
                Interop.Native.DestroyMenu(menu);
                return (added & 0xFFFF) > 0;
            });
            Com($"dados para arrastar ({label})", () => Interop.Shell.Data(keys, 0) is not null);
        }
        Com("destino de soltar da Área de Trabalho", () =>
            Interop.Shell.DesktopFolder().BindToHandler(0, Interop.Shell.BHID_SFUIObject, typeof(Interop.IDropTarget).GUID) is Interop.IDropTarget);
        var link = items.FirstOrDefault(i => i.Key.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))?.Key;
        if (link is not null)
            Com("seta de atalho", () => !IconLoader.Extract(link, 48, true)!.Pixels.SequenceEqual(IconLoader.Extract(link, 48, false)!.Pixels));

        var screens = FenceManager.Areas();
        Check(screens.All(a => screens.Count(o => a.Intersects(o)) == 1 && MonitorFromPoint(a.X + a.W / 2, a.Y + a.H / 2)),
            "áreas dos monitores nas coordenadas certas (" + string.Join(" ; ", screens.Select(a => $"{a.X},{a.Y} {a.W}x{a.H}")) + ")");

        void Exercise()
        {
            var menu = Interop.Native.CreatePopupMenu();
            var context = Interop.Shell.Menu([user], 0);
            context.QueryContextMenu(menu, 0, 1, 0x7FFF, 0);
            Interop.Native.DestroyMenu(menu);
            System.Runtime.InteropServices.Marshal.ReleaseComObject(context);
            IconLoader.Extract(link ?? user, 48, true);
        }
        Exercise(); // aquece caches do Shell
        nint me = -1; // pseudo-handle do próprio processo
        var (gdi, usr) = (GetGuiResources(me, 0), GetGuiResources(me, 1));
        for (var i = 0; i < 40; i++) Exercise();
        GC.Collect(); GC.WaitForPendingFinalizers();
        var (gdi2, usr2) = (GetGuiResources(me, 0), GetGuiResources(me, 1));
        Check(gdi2 - gdi < 20 && usr2 - usr < 20, $"sem vazamento em 40 menus e ícones (GDI {gdi}->{gdi2}, USER {usr}->{usr2})");

        // Tudo que o teste grava ou apaga fica no sandbox; a Área de Trabalho real só é lida.
        var sandbox = Path.Combine(Path.GetTempPath(), "DeskFences_QA_Sandbox");
        void Remove(string path) // só arquivos criados por este teste, só dentro do sandbox
        {
            if (!Path.GetFullPath(path).StartsWith(sandbox + "\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("fora do sandbox: " + path);
            File.Delete(path);
        }
        var run = Directory.CreateDirectory(Path.Combine(sandbox, $"run-{Environment.ProcessId}-{DateTime.Now:HHmmss}")).FullName;
        var dropFrom = Directory.CreateDirectory(Path.Combine(run, "origem")).FullName;
        var dropTo = Directory.CreateDirectory(Path.Combine(run, "destino")).FullName;
        var outside = Path.Combine(dropFrom, "deskfences-teste.txt");
        var arrived = Path.Combine(dropTo, Path.GetFileName(outside));
        File.WriteAllText(outside, "teste");
        try
        {
            Interop.Shell.DropOn(dropTo, [outside]);
            for (var i = 0; i < 50 && !File.Exists(arrived); i++) Thread.Sleep(100);
            Check(File.Exists(arrived), $"soltar numa pasta de portal (sandbox; origem {(File.Exists(outside) ? "mantida: copiou" : "removida: moveu")})");
        }
        catch (Exception e) { Check(false, $"soltar numa pasta de portal: {e.Message}"); }
        finally
        {
            if (File.Exists(outside)) Remove(outside);
            if (File.Exists(arrived)) Remove(arrived);
        }

        // Regras
        var now = new DateTime(2026, 12, 20);
        Rule R(string type, string value) => new() { Type = type, Value = value };
        Check(Rules.Matches(R("extension", "pdf, .zip"), "a.ZIP", null, now) && !Rules.Matches(R("extension", "pdf"), "a.pdfx", null, now), "regra por extensão");
        Check(Rules.Matches(R("prefix", "rel"), "Relatório.docx", null, now) && !Rules.Matches(R("name", "xyz"), "Relatório.docx", null, now), "regra por nome");
        Check(Rules.Matches(R("older", "30"), "a", now.AddDays(-40), now) && !Rules.Matches(R("newer", "30"), "a", now.AddDays(-40), now), "regra por data");
        // Pastas do sistema
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var system32 = Path.Combine(windows, "System32");
        Check(new[] { @"C:\Windows\System32", system32, system32.ToUpperInvariant() + "\\", @"\\?\" + system32, Path.Combine(windows, "SysWOW64", "x.dll"),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData) }
            .All(PathGuard.IsProtected), "pastas do sistema protegidas (System32, maiúsculas, prefixo longo, Program Files, ProgramData)");
        Check(!new[] { windows + "X", @"C:\WindowsX", DesktopItems.Folders[0], @"::{645FF040-5081-101B-9F08-00AA002F954E}",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "..", "Users") }
            .Any(PathGuard.IsProtected), "fora da guarda: WindowsX, Área de Trabalho, Lixeira, Program Files\\..\\Users");
        var comum = Path.Combine(DesktopItems.Folders[0], "b.txt");
        Check(string.Join("|", PathGuard.Recyclable([DesktopItems.RecycleBinKey, Path.Combine(windows, "x.dll"), comum])) == comum, "soltar na Lixeira: só arquivos comuns");
        var allUsers = Path.Combine(Path.GetPathRoot(windows)!, "Users", "All Users"); // link do sistema para ProgramData
        if (Directory.Exists(allUsers)) Check(PathGuard.IsProtected(allUsers) && PathGuard.IsProtected(Path.Combine(allUsers, "Microsoft")), "link para pasta do sistema protegido, também numa pasta acima (All Users\\Microsoft)");
        var systemDrive = Path.GetPathRoot(windows)!;
        Check(new[] { systemDrive, systemDrive.TrimEnd('\\'), @"\\localhost\C$\Windows", @"\\127.0.0.1\ADMIN$", $@"\\{Environment.MachineName}\C$", @"\\localhost\Users", @"\\::1\Users",
                @"\\servidor\compartilhamento", @"\\servidor\D$\x", Path.Combine(system32, "nao-existe", "x.txt") }
            .All(PathGuard.IsProtected), "raiz de disco e de compartilhamento, C$/ADMIN$, loopback e destino inexistente em pasta do sistema protegidos");
        var shortName = new System.Text.StringBuilder(260);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (GetShortPathName(programFiles, shortName, 260) > 0 && !shortName.ToString().Equals(programFiles, StringComparison.OrdinalIgnoreCase))
            Check(PathGuard.IsProtected(shortName.ToString()) && PathGuard.IsProtected(Path.Combine(shortName.ToString(), "x.txt")), $"nome 8.3 protegido ({shortName})");
        else log.Add("pulado: nome 8.3 (desligado neste disco)");
        Check(!new[] { Path.Combine(DesktopItems.Folders[0], "nao-existe.txt"), sandbox, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) }
            .Any(PathGuard.IsProtected), "fora da guarda: arquivo novo na Área de Trabalho, sandbox, pasta do usuário, Documentos");
        var dummy = new Fence { Title = "x" };
        Rule[] notepad = [new() { Type = "name", Value = "notepad", Fence = dummy.Id }];
        var guarded = items.Where(i => PathGuard.IsProtected(i.Key)).Select(i => i.Name).ToList();
        Check(guarded.Count == 0, $"nenhum item do desktop protegido (atalhos para Program Files continuam livres){(guarded.Count > 0 ? ": " + string.Join(", ", guarded) : "")}");
        Check(Rules.Target(notepad, [dummy], Path.Combine(windows, "notepad.exe")) is null
            && Rules.Target(notepad, [dummy], Path.Combine(Path.GetTempPath(), "notepad.exe")) == dummy, "regra ignora caminho protegido");
        Check(Services.TrayIcon.TryParse("Ctrl+Alt+F9", out var mods, out var vk) && mods == 3 && vk == 0x78 && !Services.TrayIcon.TryParse("Space", out _, out _), "leitura de atalhos");

        // Portal não recebe itens do desktop, e a regra escolhe a cerca.
        var portal = new Fence { Title = "portal", Folder = Path.GetTempPath() };
        var withPortal = new Settings { Fences = [portal, .. Layout.Defaults(areas[0])] };
        var destination = withPortal.Fences[2];
        var sample = items.First(i => i.Key.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase));
        Layout.Assign(withPortal, items, [new Rule { Type = "name", Value = Path.GetFileName(sample.Key), Fence = destination.Id }]);
        Check(portal.Items.Count == 0 && destination.Items.Contains(sample.Key) && withPortal.Fences.Sum(f => f.Items.Count) == items.Count, "regra aplicada e portal sem itens do desktop");
        Check(Services.IconLoader.Blur(icon!) is { } blurred && !blurred.Pixels.SequenceEqual(icon!.Pixels) && ReferenceEquals(blurred, IconLoader.Blur(icon!)), "desfoque do modo privacidade (calculado uma vez)");

        // Moldura do Shell em ícone pequeno: some; ícone cheio até a borda fica.
        var framed = new IconPixels(16, 16, new byte[16 * 16 * 4]);
        for (var y = 0; y < 16; y++)
            for (var x = 0; x < 16; x++)
                if (x < 2 || y < 2 || x > 13 || y > 13 || (x == 8 && y == 8)) framed.Pixels[(y * 16 + x) * 4 + 3] = (byte)(x == 8 && y == 8 ? 255 : 45);
        IconLoader.RemoveFrame(framed);
        var full = new IconPixels(16, 16, Enumerable.Repeat((byte)255, 16 * 16 * 4).ToArray());
        IconLoader.RemoveFrame(full);
        Check(framed.Pixels[3] == 0 && framed.Pixels[(8 * 16 + 8) * 4 + 3] == 255 && full.Pixels.All(b => b == 255), "moldura de ícone pequeno removida");

        // Arquivo de portal com o mesmo nome de um do desktop: o menu não pode trocar um pelo outro.
        // O original do desktop não é tocado: só se cria no sandbox um arquivo com o mesmo nome.
        var onDesktop = items.Select(i => i.Key).Where(k => File.Exists(k) && string.Equals(Path.GetDirectoryName(k), DesktopItems.Folders[0], StringComparison.OrdinalIgnoreCase))
            .OrderBy(k => k.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
        if (onDesktop is null) log.Add("pulado: item de portal (nenhum arquivo na Área de Trabalho para usar o nome)");
        else
        {
            var elsewhere = Path.Combine(Directory.CreateDirectory(Path.Combine(run, "homonimo")).FullName, Path.GetFileName(onDesktop));
            File.WriteAllText(elsewhere, "portal");
            try
            {
                var data = (System.Runtime.InteropServices.ComTypes.IDataObject)Interop.Shell.Data([elsewhere], 0);
                var format = new System.Runtime.InteropServices.ComTypes.FORMATETC { cfFormat = 15, dwAspect = System.Runtime.InteropServices.ComTypes.DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = System.Runtime.InteropServices.ComTypes.TYMED.TYMED_HGLOBAL };
                data.GetData(ref format, out var medium);
                var path = new System.Text.StringBuilder(600);
                DragQueryFile(medium.unionmember, 0, path, 600);
                ReleaseStgMedium(ref medium);
                Check(path.ToString().Equals(elsewhere, StringComparison.OrdinalIgnoreCase), "item de portal não vira o homônimo do desktop");
            }
            catch (Exception e) { Check(false, $"item de portal: {e.Message}"); }
            finally { Remove(elsewhere); }
        }

        // Seletor de pasta do portal: abre, não nasce minimizado e devolve o caminho ao confirmar.
        bool dialogShown = false, dialogIconic = true;
        var helper = new Thread(() =>
        {
            for (var i = 0; i < 100; i++)
            {
                Thread.Sleep(100);
                var dialog = Interop.Native.FindWindow("#32770", null);
                if (dialog == 0 || GetWindowThreadProcessId(dialog, out var pid) == 0 || pid != Environment.ProcessId) continue;
                Thread.Sleep(1500);
                (dialogShown, dialogIconic) = (true, IsIconic(dialog));
                Interop.Native.PostMessage(dialog, 0x111, 1, 0); // confirma a pasta atual
                Thread.Sleep(2000);
                Interop.Native.PostMessage(dialog, 0x10, 0, 0); // se ainda aberto, fecha
                return;
            }
        });
        helper.Start();
        var picked = Interop.FolderDialog.Pick(0);
        helper.Join();
        Check(dialogShown && !dialogIconic && Directory.Exists(picked), $"seletor de pasta do portal ({(dialogShown ? "abriu" : "não achei a janela")}, minimizado={dialogIconic}, devolveu={picked is not null})");
        Categorizer(run, items, Check, log);
        File.WriteAllLines(Path.Combine(sandbox, "selftest.log"), log);
        return failed ? 1 : 0;
    }

    // Atalhos fictícios no sandbox; o desktop real só é lido.
    static void Categorizer(string run, List<DesktopItem> real, Action<bool, string> check, List<string> log)
    {
        var root = Directory.CreateDirectory(Path.Combine(run, "categorias")).FullName;
        string Put(string relative, string text = "")
        {
            var path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            return path;
        }
        string Url(string name, string url) => Put(name + ".url", $"[InternetShortcut]\r\nURL={url}\r\n");
        string Link(string name, string target, string arguments = "")
        {
            var path = Path.Combine(root, name + ".lnk");
            var link = (SmartCategorizer.IShellLinkW)new SmartCategorizer.ShellLinkObject();
            link.SetPath(target);
            link.SetArguments(arguments);
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(path, true);
            System.Runtime.InteropServices.Marshal.ReleaseComObject(link);
            return path;
        }
        var game = Put(@"SteamLibrary\steamapps\common\X\x.exe");
        var steam = Put(@"Steam\steam.exe");
        var riot = Put(@"Riot Games\Riot Client\RiotClientServices.exe");
        var plain = Put(@"apps\coisa.exe");
        (string Path, string Kind)[] cases =
        [
            (Url("Jogo Steam", "steam://rungameid/10"), "games"),
            (Url("Jogo Epic", "com.epicgames.launcher://apps/abc?action=launch"), "games"),
            (Url("Loja Steam", "steam://open/main"), "stores"),
            (Url("Raiz GOG", "gog://"), "stores"),
            (Link("Jogo generico", game), "games"),
            (Link("Steam", steam), "stores"),
            (Link("Riot Client", riot), "stores"),
            (Link("VALORANT", riot, "--launch-product=valorant"), "games"),
            (Link("CPU-Z", plain), "utilities"),
            (Link("Jogo Hydra", Put(@"Hydra\Hydra.exe"), "hydralauncher://run?shop=steam&objectId=1"), "games"),
            (Link("Obsidian", plain), "apps"),
            (Link("Config Editor", plain), "apps"),
            (Link("Brave", plain), "web"),
        ];
        var categories = new Categories();
        var samples = cases.Select(c => new DesktopItem(c.Path, System.IO.Path.GetFileNameWithoutExtension(c.Path), "apps")).ToList();
        var stamps = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Concat(real.Select(i => i.Key).Where(File.Exists))
            .ToDictionary(p => p, File.GetLastWriteTimeUtc);
        var wrong = cases.Zip(samples).Select(z => (z.Second.Name, z.First.Kind, Got: SmartCategorizer.Classify(z.Second, categories))).Where(r => r.Got != r.Kind).ToList();
        check(wrong.Count == 0, $"classificador: {cases.Length} atalhos fictícios{(wrong.Count > 0 ? " (errados: " + string.Join(", ", wrong) + ")" : "")}");

        var settings = new Settings { Fences = Layout.Defaults(new(0, 0, 1920, 1032)) };
        Layout.Assign(settings, samples);
        var mine = new Fence { Title = "minha" };
        settings.Fences.Add(mine);
        categories.Learned[System.IO.Path.GetFileName(samples[0].Key)] = mine.Id;
        var count = settings.Fences.Count;
        var plan = SmartCategorizer.Plan(settings, samples, [], categories);
        check(settings.Fences.Count == count && plan.All(m => m.Item != samples[0]) && plan.Count == cases.Count(c => c.Kind != "apps") - 1, "prévia não altera nada e respeita o que o usuário ensinou");
        SmartCategorizer.Apply(settings, plan, categories, new(0, 0, 1920, 1032));
        check(settings.Fences.Count == count + 4 && settings.Fences.Skip(count).All(f => f.Items.Count > 0) && settings.Fences.Sum(f => f.Items.Count) == samples.Count,
            "cria só as 4 cercas com item e não perde nenhum");
        check(SmartCategorizer.Plan(settings, samples, [], categories).Count == 0, "aplicar de novo não muda nada");

        // Memória do usuário > rules.json > automática.
        var order = new Settings { Fences = Layout.Defaults(new(0, 0, 1920, 1032)) };
        var (byUser, byRule, bySmart) = (new Fence { Title = "u" }, new Fence { Title = "r" }, new Fence { Title = "s" });
        order.Fences.AddRange([byUser, byRule, bySmart]);
        Rule[] rules = [new() { Type = "extension", Value = "url", Fence = byRule.Id }];
        Layout.Assign(order, samples, rules, i => i == samples[0] ? byUser : null, _ => bySmart);
        check(byUser.Items.Count == 1 && byRule.Items.Count == 3 && bySmart.Items.Count == samples.Count - 4, "prioridade: aprendido, rules.json, automática");

        check(new[] { @"C:\x\boleto.pdf.lnk", @"C:\x\Foto.JPG .url" }.All(DesktopItems.DisguisedLink)
            && !new[] { @"C:\x\Word.lnk", @"C:\x\Versão 1.0.lnk", @"C:\x\boleto.pdf" }.Any(DesktopItems.DisguisedLink), "atalho disfarçado de arquivo mostra a seta");

        // O leitor próprio de .lnk tem que concordar com o Shell em todos os atalhos (fictícios e reais).
        var links = samples.Concat(real).Select(i => i.Key).Where(k => k.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
        var differ = links.Where(k =>
        {
            var (mine, shell) = (SmartCategorizer.ReadLink(k), SmartCategorizer.LoadLink(k));
            return !mine.Target.Equals(shell.Target, StringComparison.OrdinalIgnoreCase) || mine.Arguments != shell.Arguments;
        }).Select(k => $"{System.IO.Path.GetFileName(k)} [{SmartCategorizer.ReadLink(k)} x {SmartCategorizer.LoadLink(k)}]").ToList();
        check(differ.Count == 0, $"leitor de .lnk igual ao do Shell em {links.Count} atalhos{(differ.Count > 0 ? ": " + string.Join(", ", differ) : "")}");

        var edited = System.Text.Json.JsonSerializer.Deserialize<Categories>("""{"Learned":{"a.lnk":"1","A.lnk":"2"},"List":[null,{"Kind":"web","Title":"W"},{"Kind":"games","Title":null},{"Kind":"media","Title":"M","Keywords":["x",null]}]}""")!.Clean();
        check(edited.Learned.Count == 1 && edited.List.Count == 2 && SmartCategorizer.Classify(samples[^1], edited) == "apps", "categories.json editado com nulos não derruba");

        var hundred = Enumerable.Range(0, 100).Select(i => samples[i % samples.Count]).ToList();
        SmartCategorizer.Classify(samples[0], categories);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var item in hundred) SmartCategorizer.Classify(item, categories);
        var sandboxTime = watch.ElapsedMilliseconds;
        watch.Restart();
        var mapping = real.Select(i => $"  {i.Name} -> {SmartCategorizer.Classify(i, categories) ?? "(virtual)"}").ToList();
        var coldTime = watch.ElapsedMilliseconds;
        watch.Restart();
        foreach (var item in real) SmartCategorizer.Classify(item, categories);
        log.Add($"tempo: 100 itens fictícios {sandboxTime} ms; {real.Count} reais {coldTime} ms na 1ª vez, {watch.ElapsedMilliseconds} ms na 2ª");
        check(sandboxTime < 50, "100 itens em menos de 50 ms");
        log.AddRange(mapping);

        var network = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name).Where(n => n is "System.Net.Http" or "System.Net.Sockets").ToList();
        check(network.Count == 0, "sem bibliotecas de rede carregadas");
        check(stamps.All(s => File.Exists(s.Key) && File.GetLastWriteTimeUtc(s.Key) == s.Value), $"nenhum dos {stamps.Count} arquivos movido, apagado ou regravado");
    }
}


