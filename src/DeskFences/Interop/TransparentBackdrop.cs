using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace DeskFences.Interop;

/// <summary>Fundo 100% transparente: o cartão (cor, opacidade, cantos) é desenhado pelo XAML.</summary>
sealed class TransparentBackdrop : SystemBackdrop
{
    [StructLayout(LayoutKind.Sequential)]
    struct DispatcherQueueOptions { public int Size, ThreadType, ApartmentType; }

    [DllImport("CoreMessaging.dll")]
    static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint controller);

    static nint queueController;
    static Windows.UI.Composition.Compositor? compositor;

    static Windows.UI.Composition.Compositor Compositor
    {
        get
        {
            if (compositor is not null) return compositor;
            // O compositor do sistema exige uma DispatcherQueue do Windows.System nesta thread.
            if (Windows.System.DispatcherQueue.GetForCurrentThread() is null)
            {
                var options = new DispatcherQueueOptions { Size = Marshal.SizeOf<DispatcherQueueOptions>(), ThreadType = 2, ApartmentType = 2 };
                Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(options, out queueController));
            }
            return compositor = new Windows.UI.Composition.Compositor();
        }
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(target, xamlRoot);
        target.SystemBackdrop = Compositor.CreateColorBrush(default);
    }

    // A versão da base lança "Parâmetro incorreto" (tema ou ajuste do Windows mudou) e derrubava o app.
    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot) { }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        target.SystemBackdrop = null;
        base.OnTargetDisconnected(target);
    }
}
