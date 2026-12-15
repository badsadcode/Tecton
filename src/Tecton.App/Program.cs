using Avalonia;

namespace Tecton.App;

internal static class Program
{
    /// <summary>tecton-app [project.tct]</summary>
    [STAThread]
    public static void Main(string[] args)
    {
        // TECTON_DEBUG=1 sends Avalonia's warnings and the renderer's report to the console.
        if (Environment.GetEnvironmentVariable("TECTON_DEBUG") == "1")
            System.Diagnostics.Trace.Listeners.Add(new System.Diagnostics.ConsoleTraceListener(useErrorStream: true));
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var b = AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace(Avalonia.Logging.LogEventLevel.Warning);
        // Avalonia refuses software OpenGL (Mesa's llvmpipe) because it is slow; machines without a GPU (VMs, CI,
        // Sage's container) can opt in, and get a working but slower 3D view.
        if (Environment.GetEnvironmentVariable("TECTON_SOFTWARE_GL") == "1")
            b = b.With(new X11PlatformOptions { GlxRendererBlacklist = [] });
        return b;
    }
}
