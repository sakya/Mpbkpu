using Avalonia;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MpbkpuGUI.Models;

namespace MpbkpuGUI
{
    internal class Program
    {
        // Initialization code. Don't use any Avalonia, third-party APIs or any
        // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
        // yet and stuff might break.
        [STAThread]
        public static void Main(string[] args)
        {
            // Set current directory to the one containing the executable
            var exeDir = Path.GetDirectoryName(System.Reflection.Assembly.GetEntryAssembly()!.Location);
            Directory.SetCurrentDirectory(exeDir!);
            // Unhandled exceptions and crashes; AppSettings.SendErrorReports is applied once the settings are read
            using var errorReporting = MpbkpuLib.Utility.ErrorReporting.Init("gui");

            // Started by the scheduler of the operating system: run the job without a window
            var run = Array.IndexOf(args, Utility.ScheduledRun.Argument);
            if (run >= 0 && run + 1 < args.Length) {
                Environment.ExitCode = RunScheduled(args[run + 1]).GetAwaiter().GetResult();
                return;
            }

            BuildAvaloniaApp()
                .Start(AppMain, args);
        }

        private static async Task<int> RunScheduled(string jobId)
        {
            // settings.json belongs to the GUI, which may be open: never written here
            var settings = await LoadSettings();
            return settings == null ? 2 : await JobRuns.Run(settings, jobId);
        }

        /// <summary>
        /// Set the local paths and read the settings (null when there are none)
        /// </summary>
        private static async Task<AppSettings?> LoadSettings()
        {
            App.LocalPath = AppSettings.DefaultFolder;
            if (!Directory.Exists(App.LocalPath))
                Directory.CreateDirectory(App.LocalPath);
            App.SettingFile = AppSettings.DefaultFile;
            var res = File.Exists(App.SettingFile) ? await AppSettings.Load(App.SettingFile) : null;
            MpbkpuLib.Utility.ErrorReporting.Enabled = res?.SendErrorReports ?? true;
            return res;
        }

        // Avalonia configuration, don't remove; also used by visual designer.
        public static AppBuilder BuildAvaloniaApp()
        {
            return AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .LogToTrace()
                .UseSkia();
        }

        private static void AppMain(Application app, string[] args)
        {
            var stop = new CancellationTokenSource();
            var mApp = ((App)app);

            async void Start()
            {
                mApp.MainWindow = await InitializeApp(args);
                mApp.MainWindow.Closed += (_, __) => stop.Cancel();
                mApp.MainWindow.Show();
                mApp.MainWindow.Activate();
            }
            Start();
            mApp.Run(stop.Token);
        }

        private static async Task<Views.MainWindow> InitializeApp(string[] args)
        {
            App.Settings = await LoadSettings();
            if (App.Settings == null) {
                App.Settings = new AppSettings();
                await App.Settings.Save(App.SettingFile!);
            } else if (App.Settings.HasLegacySecrets) {
                // Move the plain-text secrets of older versions to the secret store
                await App.Settings.Save(App.SettingFile!);
            }

            // The scheduler entries follow the current executables (entries of older versions start the GUI, an update
            // may move the program): written again in the background, failures are reported when a job is saved
            var scheduled = App.Settings.Jobs.Where(j => j.Schedule is { Enabled: true }).ToList();
            if (scheduled.Count > 0 && Utility.JobScheduler.Current is { } scheduler) {
                _ = Task.Run(() =>
                {
                    foreach (var job in scheduled) {
                        try {
                            scheduler.Apply(job);
                        } catch (Exception) {
                            // ignored
                        }
                    }
                });
            }

            Localizer.Localizer.Instance.LoadLanguage(App.Settings.Language);
            App.ApplyTheme(App.Settings.Theme);
            Utility.AccentPalette.Apply(App.Settings.Accent);
            // MEGA accounts with two-factor authentication: the code is asked once per account and run of the app
            MpbkpuLib.FileManagers.Mega.TwoFactorCodeProvider = user => Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(async () =>
                (await new Dialogs.PasswordDialog(false, string.Format(Localizer.Localizer.Instance["MegaTwoFactorCode"], user), 6)
                    .Show<Dialogs.PasswordDialog.Result?>())?.Password);

            return new Views.MainWindow();
        }
    }
}
