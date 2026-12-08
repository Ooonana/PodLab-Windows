namespace PodLab.Windows;
internal static class Program
{
    [STAThread]
    static void Main()
    {
        using var singleton = new Mutex(true, @"Local\PodLab.Windows", out var first);
        if (!first) return;
        ApplicationConfiguration.Initialize();
        Application.Run(new PodLabApp());
    }
}
