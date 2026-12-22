using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Web.WebView2.Core;

namespace SectionApp.Controls;

/// <summary>
/// Hosts the bundled Three.js 3D viewer HTML inside the Sverka window using Microsoft Edge WebView2 on Windows.
/// On non-Windows platforms (or headless tests) it falls back to a harmless empty host control.
/// </summary>
public sealed class EmbeddedWebView : NativeControlHost
{
    public static readonly StyledProperty<string?> SourcePathProperty =
        AvaloniaProperty.Register<EmbeddedWebView, string?>(nameof(SourcePath));

    public string? SourcePath
    {
        get => GetValue(SourcePathProperty);
        set => SetValue(SourcePathProperty, value);
    }

    public static bool IsSupported => OperatingSystem.IsWindows();

    IntPtr hostHwnd;
    CoreWebView2Controller? controller;
    bool initializing;
    bool disposed;
    string? pendingPath;

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        if (!OperatingSystem.IsWindows())
            return base.CreateNativeControlCore(parent);

        disposed = false;
        hostHwnd = CreateWindowExW(
            0, "STATIC", string.Empty,
            WsChild | WsVisible | WsClipChildren,
            0, 0, Math.Max(1, (int)Bounds.Width), Math.Max(1, (int)Bounds.Height),
            parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

        if (hostHwnd == IntPtr.Zero)
            return base.CreateNativeControlCore(parent);

        pendingPath = SourcePath;
        Dispatcher.UIThread.Post(() => _ = InitializeWebViewAsync());
        return new PlatformHandle(hostHwnd, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        disposed = true;
        if (controller is not null)
        {
            try { controller.Close(); } catch { }
            controller = null;
        }
        if (OperatingSystem.IsWindows() && hostHwnd != IntPtr.Zero)
        {
            DestroyWindow(hostHwnd);
            hostHwnd = IntPtr.Zero;
        }
        else
        {
            base.DestroyNativeControlCore(control);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourcePathProperty)
        {
            string? path = change.GetNewValue<string?>();
            pendingPath = path;
            Navigate(path);
        }
        else if (change.Property == BoundsProperty)
        {
            UpdateBounds();
        }
    }

    async Task InitializeWebViewAsync()
    {
        if (!OperatingSystem.IsWindows() || disposed || initializing || controller is not null || hostHwnd == IntPtr.Zero)
            return;

        initializing = true;
        try
        {
            string userData = Path.Combine(Path.GetTempPath(), "Sverka.WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, userData);
            if (disposed || hostHwnd == IntPtr.Zero) return;

            var ctrl = await env.CreateCoreWebView2ControllerAsync(hostHwnd);
            if (disposed || hostHwnd == IntPtr.Zero)
            {
                ctrl.Close();
                return;
            }

            controller = ctrl;
            controller.IsVisible = true;
            UpdateBounds();
            Navigate(pendingPath ?? SourcePath);
        }
        catch
        {
            // WebView2 Runtime may be absent; the toolbar keeps the "В браузере" button available.
        }
        finally
        {
            initializing = false;
        }
    }

    void Navigate(string? path)
    {
        if (controller?.CoreWebView2 is null || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;
        try { controller.CoreWebView2.Navigate(new Uri(path).AbsoluteUri); }
        catch { }
    }

    void UpdateBounds()
    {
        if (controller is null) return;
        double scale = (TopLevel.GetTopLevel(this))?.RenderScaling ?? 1.0;
        int w = Math.Max(1, (int)Math.Round(Bounds.Width * scale));
        int h = Math.Max(1, (int)Math.Round(Bounds.Height * scale));
        try
        {
            controller.Bounds = new System.Drawing.Rectangle(0, 0, w, h);
            controller.NotifyParentWindowPositionChanged();
        }
        catch { }
    }

    const int WsChild = 0x40000000;
    const int WsVisible = 0x10000000;
    const int WsClipChildren = 0x02000000;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowExW(
        int exStyle, string className, string windowName, int style,
        int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool DestroyWindow(IntPtr hwnd);
}
