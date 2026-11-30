using System;
using System.Diagnostics;
using System.IO;

namespace MpbkpuGUI.Utility;

/// <summary>
/// Registers the scheduled jobs in the scheduler of the operating system, for the current user (no administrator rights,
/// no stored password): Windows Task Scheduler, systemd user timers on Linux, launchd agents on macOS. Each entry
/// runs the job by its id with the CLI (<see cref="Command"/>).
/// </summary>
public abstract class JobScheduler
{
    /// <summary>
    /// The scheduler of this operating system, null when none is supported
    /// </summary>
    public static JobScheduler? Current { get; } =
        OperatingSystem.IsWindows() ? new WindowsTask() :
        OperatingSystem.IsLinux() ? new SystemdTimer() :
        OperatingSystem.IsMacOS() ? new LaunchAgent() : null;

    /// <summary>
    /// Create, replace or delete the entry of a job to match its schedule
    /// </summary>
    public void Apply(Job job)
    {
        if (job.Schedule is { Enabled: true } schedule && schedule.Days.Count > 0)
            Register(job, schedule);
        else
            Delete(job.Id);
    }

    /// <summary>
    /// Delete the entry of a job, when it exists
    /// </summary>
    public abstract void Delete(string jobId);

    protected abstract void Register(Job job, JobSchedule schedule);

    /// <summary>
    /// The command started by the scheduler, program first: the CLI next to the GUI (installer) runs the job with
    /// "runJob -j id -y"; on Windows through "conhost --headless", so no console window opens while the user works.
    /// Without the CLI (development builds) this program runs it without a window (<see cref="ScheduledRun.Argument"/>).
    /// </summary>
    protected static string[] Command(Job job)
    {
        var cli = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "mpbkpu.exe" : "mpbkpu");
        if (!File.Exists(cli))
            return [Environment.ProcessPath!, ScheduledRun.Argument, job.Id];
        string[] runJob = [cli, "runJob", "-j", job.Id, "-y"];
        return OperatingSystem.IsWindows()
            ? [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "conhost.exe"), "--headless", .. runJob]
            : runJob;
    }

    /// <summary>
    /// Run a command of the operating system and wait for it
    /// </summary>
    /// <param name="throwOnError">Throw with its error output when it fails, else return false</param>
    protected static bool RunCommand(bool throwOnError, string fileName, params string[] args)
    {
        var info = new ProcessStartInfo(fileName)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        // Both streams read at once: a full pipe would block the command
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEnd();
        output.Wait();
        process.WaitForExit();
        if (process.ExitCode == 0)
            return true;
        if (throwOnError)
            throw new Exception(string.IsNullOrWhiteSpace(error) ? $"{fileName}: exit code {process.ExitCode}" : error.Trim());
        return false;
    }
}
