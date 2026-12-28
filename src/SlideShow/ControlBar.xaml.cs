using System.Windows;
using System.Windows.Interop;

namespace SlideShow;

/// <summary>Separate window, because WPF content cannot be drawn on top of the native video surface.</summary>
public partial class ControlBar : Window
{
    public ControlBar()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Native.MakeNonActivating(new WindowInteropHelper(this).Handle);
    }

    internal void Place(MonitorInfo monitor)
    {
        var scale = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;
        int w = (int)(ActualWidth * scale), h = (int)(ActualHeight * scale);
        Native.SetWindowPos(new WindowInteropHelper(this).Handle, 0,
            monitor.Left + (monitor.Width - w) / 2, monitor.Top + monitor.Height - h - (int)(36 * scale), 0, 0,
            Native.NoSize | Native.NoZOrder | Native.NoActivate);
    }
}
