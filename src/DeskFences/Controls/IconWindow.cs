using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using DeskFences.Core;
using DeskFences.Interop;
using DeskFences.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;
using static DeskFences.Interop.Native;

namespace DeskFences.Controls;

/// <summary>Ícone fora das cercas: a Lixeira (fixa no canto), um item solto (arrastável) ou a camada que recebe o que é largado no papel de parede.</summary>
sealed class IconWindow : Window
{
    public enum Kind { Trash, Loose, Catcher }

    public nint Hwnd { get; }
    public string Key { get; }
    readonly Kind kind;
    readonly FenceManager manager;
    readonly Grid root = new();
    POINT start, origin;
    bool pressed, moved, over;
    long lastClick;

    public IconWindow(FenceManager manager, Kind kind, string key = "")
    {
        (this.manager, this.kind, Key) = (manager, kind, key);
        Content = root;
        ((OverlappedPresenter)AppWindow.Presenter).SetBorderAndTitleBar(false, false);
        AppWindow.IsShownInSwitchers = false;
        Hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        FenceHost.Prepare(Hwnd);
        SystemBackdrop = new TransparentBackdrop();

        if (kind == Kind.Catcher)
        {
            root.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); // alfa 0 não receberia o arraste
            root.AllowDrop = true;
            root.DragOver += (_, e) => Accept(e, manager.Dragging is { } k && k.All(manager.Items.ContainsKey), "Deixar solto aqui");
            root.Drop += (_, _) =>
            {
                if (manager.Dragging is not { } keys) return;
                GetCursorPos(out var p);
                DispatcherQueue.TryEnqueue(() => manager.Loosen(keys, p.X, p.Y));
            };
        }
        else
        {
            root.CornerRadius = new CornerRadius(8);
            root.BorderThickness = new Thickness(1);
            root.BorderBrush = new SolidColorBrush(Color.FromArgb(40, 128, 128, 128));
            root.ActualThemeChanged += (_, _) => Paint();
            root.Loaded += (_, _) => { Paint(); Place(); FenceHost.Repaint(Hwnd); };
            root.RightTapped += (_, e) => { e.Handled = true; DispatcherQueue.TryEnqueue(() => { if (kind == Kind.Trash) manager.TrashMenu(); else manager.LooseMenu(Key); }); };
            if (kind == Kind.Trash) BuildTrash(); else BuildLoose();
        }
        var box = Box();
        DesktopShell.Anchor(Hwnd, box.X, box.Y, box.W, box.H);
    }

    static void Accept(DragEventArgs e, bool ok, string caption)
    {
        if (!ok) return;
        e.AcceptedOperation = DataPackageOperation.Copy; // a origem só oferece copiar/atalho
        e.DragUIOverride.IsGlyphVisible = false;
        e.DragUIOverride.Caption = caption;
    }

    void BuildTrash()
    {
        root.Children.Add(new FontIcon { Glyph = "\uE74D", FontSize = 28 });
        ToolTipService.SetToolTip(root, "Lixeira: solte itens aqui");
        root.Tapped += (_, _) => manager.OpenTrash(Hwnd);
        root.AllowDrop = true;
        root.DragOver += (_, e) => Accept(e, manager.Dragging is not null || e.DataView.Contains(StandardDataFormats.StorageItems), "Mover para a Lixeira");
        root.Drop += async (_, e) =>
        {
            if (manager.Dragging is { } keys) { DispatcherQueue.TryEnqueue(() => manager.Trash(keys)); return; } // lido já: DropCompleted zera
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            var deferral = e.GetDeferral();
            try
            {
                var paths = (await e.DataView.GetStorageItemsAsync()).Select(i => i.Path).Where(p => p.Length > 0).ToList();
                DispatcherQueue.TryEnqueue(() => manager.Trash(paths));
            }
            catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException) { }
            finally { deferral.Complete(); }
        };
    }

    // Arraste por ponteiro: move a própria janela; solto sobre uma cerca ou a Lixeira, o item vai para lá.
    void BuildLoose()
    {
        var name = manager.Items.GetValueOrDefault(Key)?.Name ?? Path.GetFileName(Key);
        var image = new Image { Width = 40, Height = 40 };
        var panel = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(image);
        panel.Children.Add(new TextBlock { Text = name, FontSize = 12, MaxLines = 2, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center });
        root.Children.Add(panel);
        ToolTipService.SetToolTip(root, name);
        _ = LoadIcon(image);

        root.PointerEntered += (_, _) => { over = true; Paint(); };
        root.PointerExited += (_, _) => { over = false; Paint(); };
        root.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(root).Properties.IsLeftButtonPressed) return;
            GetCursorPos(out start);
            var f = Frame;
            (origin.X, origin.Y) = (f.X, f.Y);
            (pressed, moved) = (true, false);
            root.CapturePointer(e.Pointer);
        };
        root.PointerMoved += (_, _) =>
        {
            if (!pressed) return;
            GetCursorPos(out var p);
            moved |= Math.Abs(p.X - start.X) + Math.Abs(p.Y - start.Y) > 8;
            if (!moved) return;
            var at = manager.Visible(Frame with { X = origin.X + p.X - start.X, Y = origin.Y + p.Y - start.Y }); // não sai da tela
            SetWindowPos(Hwnd, 0, at.X, at.Y, 0, 0, 0x15); // NOSIZE | NOZORDER | NOACTIVATE
        };
        root.PointerReleased += (_, e) =>
        {
            if (!pressed) return;
            pressed = false;
            root.ReleasePointerCapture(e.Pointer);
            if (moved)
            {
                GetCursorPos(out var p);
                var f = Frame;
                DispatcherQueue.TryEnqueue(() => manager.Released(Key, p.X, p.Y, f.X, f.Y));
                return;
            }
            var now = Environment.TickCount64;
            if (manager.Settings.Defaults.SingleClick || now - lastClick <= GetDoubleClickTime()) manager.Open(Key, Hwnd);
            lastClick = now;
        };
    }

    async Task LoadIcon(Image image)
    {
        if (await IconLoader.Get(Key, (int)(40 * GetDpiForWindow(Hwnd) / 96.0), true) is not { } icon) return;
        var bitmap = new WriteableBitmap(icon.Width, icon.Height);
        using (var stream = bitmap.PixelBuffer.AsStream()) stream.Write(icon.Pixels);
        image.Source = bitmap;
    }

    public Box Frame
    {
        get { GetWindowRect(Hwnd, out var r); return new(r.L, r.T, r.R - r.L, r.B - r.T); }
    }

    Box Box()
    {
        var areas = FenceManager.Areas();
        if (kind == Kind.Catcher)
        {
            int left = areas.Min(a => a.X), top = areas.Min(a => a.Y);
            return new(left, top, areas.Max(a => a.Right) - left, areas.Max(a => a.Bottom) - top);
        }
        var scale = GetDpiForWindow(Hwnd) / 96.0;
        if (kind == Kind.Trash)
        {
            int side = (int)(64 * scale), gap = (int)(8 * scale);
            return new(areas[0].Right - side - gap, areas[0].Bottom - side - gap, side, side);
        }
        var at = manager.Settings.Loose.FirstOrDefault(l => l.Key.Equals(Key, StringComparison.OrdinalIgnoreCase));
        return manager.Visible(new(at?.X ?? 0, at?.Y ?? 0, (int)(84 * scale), (int)(92 * scale)));
    }

    public void Place()
    {
        var box = Box();
        SetWindowPos(Hwnd, 0, box.X, box.Y, box.W, box.H, 0x14); // NOZORDER | NOACTIVATE
    }

    public void Paint()
    {
        if (kind == Kind.Catcher) return;
        root.Background = new SolidColorBrush(root.ActualTheme == ElementTheme.Light ? Color.FromArgb(153, 243, 243, 243) : Color.FromArgb(153, 32, 32, 32));
        if (kind == Kind.Loose)
        {
            // Item solto também respeita a privacidade: só aparece sob o mouse.
            var secret = manager.Settings.Privacy && !over;
            root.Children[0].Opacity = secret ? 0 : 1;
            ToolTipService.SetToolTip(root, secret ? null : manager.Items.GetValueOrDefault(Key)?.Name);
        }
        if (kind != Kind.Trash || root.Children.FirstOrDefault() is not FontIcon icon) return;
        root.CornerRadius = new CornerRadius(8);
        root.BorderThickness = new Thickness(1);
        root.BorderBrush = new SolidColorBrush(Color.FromArgb(40, 128, 128, 128));
        ButtonStyle.Apply(root, icon, manager.Settings.IconStyle, manager.Settings.IconColor, 7); // vermelho no fundo colorido
        root.Opacity = Math.Clamp(manager.Settings.IconOpacity, 0.2, 1);
    }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [DllImport("user32")] static extern bool GetWindowRect(nint hwnd, out RECT r);
    [DllImport("user32")] static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32")] static extern uint GetDoubleClickTime();
}
