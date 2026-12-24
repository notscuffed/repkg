using System;
using Avalonia;

namespace RePKG.Linux
{
    internal static class LinuxProgram
    {
        [STAThread]
        private static void Main(string[] args)
        {
            // No arguments on a desktop: open the window. Anything else is the regular command line.
            if (args.Length == 0 && HasDisplay())
                BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            else
                Program.Main(args);
        }

        private static bool HasDisplay() =>
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"));

        public static AppBuilder BuildAvaloniaApp() =>
            AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont();
    }
}
