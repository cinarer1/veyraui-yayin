using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using VeyraUI.Core.Settings;
using VeyraUI.Presentation;
using Microsoft.Win32;

namespace VeyraUI.App.Services;

public sealed class WpfDispatcher(System.Windows.Threading.Dispatcher dispatcher) : IDispatcher
{
    public void Post(Action action) => dispatcher.BeginInvoke(action);
}

public sealed class WpfFilePicker : IFilePicker
{
    public string? PickFile(string title, string filter)
    {
        var dlg = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true, Multiselect = false };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    public string? PickSaveFile(string title, string filter, string suggestedName)
    {
        var dlg = new SaveFileDialog { Title = title, Filter = filter, FileName = suggestedName, AddExtension = true, OverwritePrompt = true };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }
}

public sealed class WpfShellService : IShellService
{
    public void OpenFolder(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }
}

public sealed class WpfDialogService(Func<Window?> owner) : IDialogService
{
    public Task<bool> ShowAsync(DialogViewModel dialog)
    {
        var w = new DialogWindow(dialog) { Owner = owner() };
        var result = w.ShowDialog() == true;
        dialog.Accepted = result;
        return Task.FromResult(result);
    }
}

/// <summary>Windows 11 niceties for a window: dark title bar and rounded corners. Silently does nothing where unsupported.</summary>
public static class DwmHelper
{
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static void Apply(Window window, bool dark)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            var useDark = dark ? 1 : 0;
            if (DwmSetWindowAttribute(hwnd, 20, ref useDark, sizeof(int)) != 0)   // DWMWA_USE_IMMERSIVE_DARK_MODE (Windows 10 2004+)
                DwmSetWindowAttribute(hwnd, 19, ref useDark, sizeof(int));        // older Windows 10 builds
            var round = 2;                                                         // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));              // DWMWA_WINDOW_CORNER_PREFERENCE (Windows 11)
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    }
}

public static class ThemeManager
{
    public static bool IsDark { get; private set; } = true;

    public static void Apply(ThemeMode mode)
    {
        IsDark = mode switch { ThemeMode.Dark or ThemeMode.Aurora => true, ThemeMode.Light => false, _ => SystemPrefersDark() };
        var palette = mode == ThemeMode.Aurora ? "Aurora" : IsDark ? "Dark" : "Light";
        var dict = new ResourceDictionary { Source = new Uri($"pack://application:,,,/VeyraUI;component/Themes/{palette}.xaml", UriKind.Absolute) };
        var merged = Application.Current.Resources.MergedDictionaries;
        var old = merged.FirstOrDefault(d => d.Source != null && (d.Source.OriginalString.EndsWith("Dark.xaml", StringComparison.OrdinalIgnoreCase) || d.Source.OriginalString.EndsWith("Light.xaml", StringComparison.OrdinalIgnoreCase) || d.Source.OriginalString.EndsWith("Aurora.xaml", StringComparison.OrdinalIgnoreCase)));
        if (old != null) merged.Remove(old);
        merged.Insert(0, dict);
        foreach (Window w in Application.Current.Windows) DwmHelper.Apply(w, IsDark);
    }

    private static bool SystemPrefersDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return true; }
    }
}
