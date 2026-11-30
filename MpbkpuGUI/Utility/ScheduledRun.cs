using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using MpbkpuLib.Settings;

namespace MpbkpuGUI.Utility;

/// <summary>
/// The GUI side of the runs outside its window (<see cref="JobRuns"/>): the scheduler of the operating system starts
/// this program with <see cref="Argument"/> and the job id; the results are merged into the settings of the GUI.
/// </summary>
public static class ScheduledRun
{
    public const string Argument = "--run-job";

    /// <summary>
    /// The error of a failed run, in the language of the GUI (the run itself has no localizer)
    /// </summary>
    public static string? GetErrorText(this JobRuns.Result result)
    {
        var localizer = Localizer.Localizer.Instance;
        if (result.PasswordNotSaved)
            return localizer["SchedulePasswordMissing"];
        if (result.MissingSecret != null)
            return string.Format(localizer["ScheduleSecretMissing"], localizer[result.MissingSecret], result.MissingSecretPath);
        return result.ErrorMessage;
    }

    /// <summary>
    /// <see cref="JobRuns.MergeResults"/> on the settings of the GUI, saved when something changed
    /// </summary>
    public static async Task<List<(Job Job, JobRuns.Result Result)>> MergeAndSave()
    {
        var merged = JobRuns.MergeResults(App.Settings!);
        if (merged.Count > 0)
            await App.Settings!.Save(App.SettingFile!);
        return merged;
    }

    /// <summary>
    /// Open the log of the last run outside the GUI with the default application
    /// </summary>
    public static async Task OpenLog(Avalonia.Visual visual, string jobId)
    {
        if (Avalonia.Controls.TopLevel.GetTopLevel(visual)?.Launcher is { } launcher)
            await Avalonia.Platform.Storage.LauncherExtensions.LaunchFileInfoAsync(launcher, new FileInfo(JobRuns.GetLogFile(jobId)));
    }
}
