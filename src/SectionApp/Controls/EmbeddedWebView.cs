using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Web.WebView2.Core;

namespace SectionApp.Controls;

/// <summary>
/// Hosts the bundled Three.js 3D viewer HTML inside the Sverka window using Microsoft Edge WebView2 on Windows.
/// All WebView2 types are isolated in a nested bridge so switching tabs never loads WebView2 assemblies prematurely.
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

    /// <summary>Raised on the UI thread when WebView2 cannot be initialized (e.g. missing runtime or loader).</summary>
    public event Action<string>? Failed;

    IntPtr hostHwnd;
    WebView2Bridge? bridge;
    bool disposed;
    string? pendingPath;

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        if (!OperatingSystem.IsWindows())
            return base.CreateNativeControlCore(parent);

        try
        {
            disposed = false;
            hostHwnd = CreateWindowExW(
                0, "STATIC", string.Empty,
                WsChild | WsVisible | WsClipChildren,
                0, 0, Math.Max(1, (int)Bounds.Width), Math.Max(1, (int)Bounds.Height),
                parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

            if (hostHwnd == IntPtr.Zero)
            {
                ReportFailure("Не удалось создать дочернее окно для 3D-вида.");
                return base.CreateNativeControlCore(parent);
            }

            pendingPath = SourcePath;
            Dispatcher.UIThread.Post(() =>
            {
                try { StartBridge(); }
                catch (Exception ex) { ReportFailure(ex.Message); }
            });
            return new PlatformHandle(hostHwnd, "HWND");
        }
        catch (Exception ex)
        {
            ReportFailure(ex.Message);
            return base.CreateNativeControlCore(parent);
        }
    }

    void StartBridge()
    {
        if (!OperatingSystem.IsWindows() || disposed || bridge is not null || hostHwnd == IntPtr.Zero)
            return;

        bridge = new WebView2Bridge(
            hostHwnd,
            () => (TopLevel.GetTopLevel(this))?.RenderScaling ?? 1.0,
            () => Bounds,
            () => pendingPath ?? SourcePath,
            () => disposed,
            ReportFailure);
        _ = bridge.InitializeAsync();
    }

    void ReportFailure(string message)
    {
        if (disposed) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!disposed) Failed?.Invoke(message);
        });
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        disposed = true;
        try { bridge?.Dispose(); }
        catch { }
        bridge = null;

        if (OperatingSystem.IsWindows() && hostHwnd != IntPtr.Zero)
        {
            try { DestroyWindow(hostHwnd); }
            catch { }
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
        try
        {
            if (change.Property == SourcePathProperty)
            {
                string? path = change.GetNewValue<string?>();
                pendingPath = path;
                bridge?.Navigate(path);
            }
            else if (change.Property == BoundsProperty)
            {
                bridge?.UpdateBounds();
            }
        }
        catch (Exception ex)
        {
            ReportFailure(ex.Message);
        }
    }

    sealed class WebView2Bridge(
        IntPtr hwnd,
        Func<double> getScale,
        Func<Rect> getBounds,
        Func<string?> getInitialPath,
        Func<bool> isDisposed,
        Action<string> onError) : IDisposable
    {
        CoreWebView2Controller? controller;
        bool initializing;

        public async Task InitializeAsync()
        {
            if (isDisposed() || initializing || controller is not null || hwnd == IntPtr.Zero)
                return;

            initializing = true;
            try
            {
                string userData = Path.Combine(Path.GetTempPath(), "Sverka.WebView2");
                var env = await CoreWebView2Environment.CreateAsync(null, userData);
                if (isDisposed() || hwnd == IntPtr.Zero) return;

                var ctrl = await env.CreateCoreWebView2ControllerAsync(hwnd);
                if (isDisposed() || hwnd == IntPtr.Zero)
                {
                    ctrl.Close();
                    return;
                }

                controller = ctrl;
                controller.IsVisible = true;
                UpdateBounds();
                Navigate(getInitialPath());
            }
            catch (Exception ex)
            {
                onError(ex.Message);
            }
            finally
            {
                initializing = false;
            }
        }

        public void Navigate(string? path)
        {
            if (controller?.CoreWebView2 is null || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return;
            try { controller.CoreWebView2.Navigate(new Uri(path).AbsoluteUri); }
            catch (Exception ex) { onError(ex.Message); }
        }

        public void UpdateBounds()
        {
            if (controller is null) return;
            try
            {
                double scale = getScale();
                var bounds = getBounds();
                int w = Math.Max(1, (int)Math.Round(bounds.Width * scale));
                int h = Math.Max(1, (int)Math.Round(bounds.Height * scale));
                controller.Bounds = new System.Drawing.Rectangle(0, 0, w, h);
                controller.NotifyParentWindowPositionChanged();
            }
            catch { }
        }

        public void Dispose()
        {
            if (controller is null) return;
            try { controller.Close(); }
            catch { }
            controller = null;
        }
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
