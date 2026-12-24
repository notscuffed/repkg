using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace RePKG.Linux
{
    public partial class MainWindow : Window
    {
        private const int MaxLogLength = 500_000;

        private readonly StringBuilder _pendingOutput = new StringBuilder();
        private readonly DispatcherTimer _logTimer;
        private Process _process;
        private bool _cancelled;

        public MainWindow()
        {
            InitializeComponent();

            OutputBox.Text = Path.Combine(HomeDirectory, "RePKG");

            // Output arrives far quicker than a text box can redraw, so show it in batches
            _logTimer = new DispatcherTimer {Interval = TimeSpan.FromMilliseconds(100)};
            _logTimer.Tick += (_, _) => FlushLog();

            Closing += (_, _) => KillProcess();
        }

        private static string HomeDirectory =>
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        #region Pickers

        private async void PickInputFile(object sender, RoutedEventArgs e)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select a PKG or TEX file",
                SuggestedStartLocation = await GetInputStartLocation(),
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Wallpaper Engine files") {Patterns = new[] {"*.pkg", "*.tex"}},
                    FilePickerFileTypes.All
                }
            });

            SetPath(InputBox, files);
        }

        private async void PickInputFolder(object sender, RoutedEventArgs e)
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Select a folder with PKG or TEX files",
                SuggestedStartLocation = await GetInputStartLocation()
            });

            SetPath(InputBox, folders);
        }

        private async void PickOutputFolder(object sender, RoutedEventArgs e)
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Select the output folder"
            });

            SetPath(OutputBox, folders);
        }

        private static void SetPath(TextBox box, IReadOnlyList<IStorageItem> items)
        {
            var path = items.FirstOrDefault()?.TryGetLocalPath();

            if (path != null)
                box.Text = path;
        }

        // Start in the Wallpaper Engine workshop folder if Steam is installed in a usual place
        private async Task<IStorageFolder> GetInputStartLocation()
        {
            var steamDirectories = new[]
            {
                ".local/share/Steam",
                ".steam/steam",
                ".var/app/com.valvesoftware.Steam/.local/share/Steam",
                "snap/steam/common/.local/share/Steam"
            };

            var workshop = steamDirectories
                .Select(x => Path.Combine(HomeDirectory, x, "steamapps/workshop/content/431960"))
                .FirstOrDefault(Directory.Exists);

            return workshop == null ? null : await StorageProvider.TryGetFolderFromPathAsync(workshop);
        }

        #endregion

        #region Commands

        private async void RunExtract(object sender, RoutedEventArgs e)
        {
            if (!TryGetInput(out var input))
                return;

            if (string.IsNullOrWhiteSpace(OutputBox.Text))
            {
                Status.Text = "Select an output folder first";
                return;
            }

            var args = new List<string> {"extract", "--output", GetFullPath(OutputBox.Text)};

            AddFlag(args, ConvertTex.IsChecked != true, "--no-tex-convert");
            AddFlag(args, Overwrite.IsChecked == true, "--overwrite");
            AddFlag(args, SingleDir.IsChecked == true, "--singledir");
            AddFlag(args, Recursive.IsChecked == true, "--recursive");
            AddFlag(args, CopyProject.IsChecked == true, "--copyproject");
            AddFlag(args, UseName.IsChecked == true, "--usename");
            AddFlag(args, TexFolder.IsChecked == true, "--tex");

            if (ExtMode.SelectedIndex > 0)
            {
                var extensions = string.Join(",", (Extensions.Text ?? string.Empty)
                    .Split(new[] {',', ' '}, StringSplitOptions.RemoveEmptyEntries));

                if (extensions.Length == 0)
                {
                    Status.Text = "Enter at least one extension";
                    return;
                }

                args.Add(ExtMode.SelectedIndex == 1 ? "--onlyexts" : "--ignoreexts");
                args.Add(extensions);
            }

            args.Add(input);
            await RunCommand(args);
        }

        private async void RunInfo(object sender, RoutedEventArgs e)
        {
            if (TryGetInput(out var input))
                await RunCommand(new List<string>
                    {"info", "--printentries", "--sort", "--projectinfo", "title,type", input});
        }

        private bool TryGetInput(out string input)
        {
            input = null;

            if (string.IsNullOrWhiteSpace(InputBox.Text))
            {
                Status.Text = "Select an input file or folder first";
                return false;
            }

            input = GetFullPath(InputBox.Text);

            if (File.Exists(input) || Directory.Exists(input))
                return true;

            Status.Text = "Input does not exist";
            return false;
        }

        private static string GetFullPath(string path)
        {
            path = path.Trim();

            if (path == "~" || path.StartsWith("~/"))
                path = HomeDirectory + path.Substring(1);

            return Path.GetFullPath(path, HomeDirectory);
        }

        private static void AddFlag(ICollection<string> args, bool condition, string flag)
        {
            if (condition)
                args.Add(flag);
        }

        // Runs this same executable in command line mode, which keeps the window
        // responsive and makes cancelling safe
        private async Task RunCommand(IEnumerable<string> args)
        {
            var startInfo = new ProcessStartInfo(Environment.ProcessPath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            foreach (var arg in args)
                startInfo.ArgumentList.Add(arg);

            Log.Text = string.Empty;
            Status.Text = "Working…";
            _cancelled = false;
            SetRunning(true);

            try
            {
                using (_process = new Process {StartInfo = startInfo})
                {
                    _process.OutputDataReceived += (_, e) => AppendLog(e.Data);
                    _process.ErrorDataReceived += (_, e) => AppendLog(e.Data);
                    _process.Start();
                    _process.BeginOutputReadLine();
                    _process.BeginErrorReadLine();
                    await _process.WaitForExitAsync();

                    Status.Text = _cancelled ? "Cancelled"
                        : _process.ExitCode == 0 ? "Finished"
                        : $"Failed (exit code {_process.ExitCode}), see log";
                }
            }
            catch (Exception e)
            {
                AppendLog(e.ToString());
                Status.Text = "Failed, see log";
            }
            finally
            {
                _process = null;
                SetRunning(false);
                FlushLog();
            }
        }

        private void SetRunning(bool running)
        {
            ExtractButton.IsEnabled = !running;
            InfoButton.IsEnabled = !running;
            CancelButton.IsEnabled = running;
            _logTimer.IsEnabled = running;
        }

        private void Cancel(object sender, RoutedEventArgs e)
        {
            _cancelled = true;
            KillProcess();
        }

        private void KillProcess()
        {
            try
            {
                _process?.Kill();
            }
            catch (InvalidOperationException)
            {
                // Already exited
            }
        }

        private void OpenOutput(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(OutputBox.Text))
                return;

            var path = GetFullPath(OutputBox.Text);

            if (!Directory.Exists(path))
            {
                Status.Text = "Output folder does not exist yet";
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo("xdg-open") {ArgumentList = {path}})?.Dispose();
            }
            catch (Exception)
            {
                Status.Text = "Could not open the folder (xdg-open is missing)";
            }
        }

        #endregion

        #region Log

        // Called from background threads
        private void AppendLog(string line)
        {
            if (line == null)
                return;

            lock (_pendingOutput)
                _pendingOutput.AppendLine(line);
        }

        private void FlushLog()
        {
            string text;

            lock (_pendingOutput)
            {
                if (_pendingOutput.Length == 0)
                    return;

                text = Log.Text + _pendingOutput;
                _pendingOutput.Clear();
            }

            if (text.Length > MaxLogLength)
                text = text.Substring(text.Length - MaxLogLength);

            Log.Text = text;
            Log.CaretIndex = text.Length;
        }

        #endregion
    }
}
