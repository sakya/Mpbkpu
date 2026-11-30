using MpbkpuLib.Abstracts;
using MpbkpuLib.Jobs;
using Newtonsoft.Json;
using Backup = MpbkpuLib.DataModel.Backup;

namespace MpbkpuLib.Settings;

/// <summary>
/// Runs of the jobs of the GUI started outside its window: by the scheduler of the operating system (the GUI executable
/// without a window) or by the CLI. Each run writes its result and its log to files of its own; the GUI, which may be
/// open at the same time and owns settings.json, merges the results into the jobs (<see cref="MergeResults"/>).
/// A lock per job prevents two runs of the same job in any process.
/// </summary>
public static class JobRuns
{
    /// <param name="EndedAt">When the run ended (local time)</param>
    /// <param name="PasswordNotSaved">The backup is encrypted and its password is not saved</param>
    /// <param name="MissingSecret">The required secret a position lacks (<see cref="Job.Position.MissingSecret"/>)</param>
    /// <param name="MissingSecretPath">The path of that position</param>
    public record Result(string JobId, DateTime StartedAt, DateTime EndedAt, Backup.Results Outcome, string? ErrorMessage,
        bool PasswordNotSaved = false, string? MissingSecret = null, string? MissingSecretPath = null);

    private static string Folder(string name)
    {
        var res = Path.Combine(AppSettings.DefaultFolder, name);
        Directory.CreateDirectory(res);
        return res;
    }

    /// <summary>
    /// The log of the last run of a job started outside the GUI
    /// </summary>
    public static string GetLogFile(string jobId) => Path.Combine(Folder("logs"), $"{jobId}.log");

    private static string GetResultFile(string jobId) => Path.Combine(Folder("scheduled"), $"{jobId}.json");

    /// <summary>
    /// Lock a job against a second run (GUI, scheduler or CLI) in any process; released when disposed or when the
    /// process ends
    /// </summary>
    /// <returns>Null when the job is already running</returns>
    public static IDisposable? TryLock(string jobId)
    {
        try {
            return new FileStream(Path.Combine(Folder("locks"), $"{jobId}.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite,
                FileShare.None, 1, FileOptions.DeleteOnClose);
        } catch (IOException) {
            return null;
        }
    }

    /// <summary>
    /// The job with an id, or with a name (ignoring the case)
    /// </summary>
    /// <exception cref="ArgumentException">No job, or more jobs with that name</exception>
    public static Job FindJob(AppSettings settings, string idOrName)
    {
        var byId = settings.Jobs.FirstOrDefault(j => j.Id == idOrName);
        if (byId != null)
            return byId;
        var byName = settings.Jobs.Where(j => string.Equals(j.Name, idOrName, StringComparison.CurrentCultureIgnoreCase)).ToList();
        return byName.Count switch
        {
            1 => byName[0],
            0 => throw new ArgumentException($"No job named {idOrName}"),
            _ => throw new ArgumentException($"More jobs are named {idOrName}: use the id")
        };
    }

    /// <summary>
    /// Run a job without a window and without confirmations (like the CLI with -y: a space warning goes to the log)
    /// </summary>
    /// <returns>Exit code: 0 completed, 1 failed, 2 already running or unknown job</returns>
    public static async Task<int> Run(AppSettings settings, string jobId)
    {
        var job = settings.Jobs.FirstOrDefault(j => j.Id == jobId);
        if (job == null)
            return 2;
        using var jobLock = TryLock(jobId);
        if (jobLock == null)
            return 2;

        var started = DateTime.Now;
        var outcome = Backup.Results.Error;
        string? error = null;
        var passwordNotSaved = false;
        var missingSecret = job.GetPositionWithMissingSecret();
        try {
            if (job is BackupJob { Encrypted: true } backup && string.IsNullOrEmpty(backup.Password)) {
                passwordNotSaved = true;
            } else if (missingSecret == null) {
                var log = GetLogFile(jobId);
                File.Delete(log);
                using var libraryJob = CreateLibraryJob(job, s =>
                {
                    s.LogFile = log;
                    s.LogLevel = BaseJobSettings.LogLevels.Info;
                });
                var res = await libraryJob.Run(CancellationToken.None);
                outcome = res.Result ?? (res.Success ? Backup.Results.Completed : Backup.Results.Error);
                error = res.ErrorMessage;
            }
        } catch (Exception ex) {
            error = ex.Message;
        }

        WriteResult(new Result(jobId, started, DateTime.Now, outcome, error, passwordNotSaved,
            missingSecret?.MissingSecret, missingSecret?.FullPath));
        return outcome is Backup.Results.Completed or Backup.Results.CompletedWithWarnings ? 0 : 1;
    }

    /// <summary>
    /// The library job of a job
    /// </summary>
    /// <param name="configure">Changes to its settings (log), applied before the job is created: it opens its log then</param>
    public static BaseJob CreateLibraryJob(Job job, Action<BaseJobSettings>? configure = null)
    {
        T Configure<T>(T settings) where T : BaseJobSettings
        {
            configure?.Invoke(settings);
            return settings;
        }

        return job switch
        {
            BackupJob backup => new Jobs.BackupJob(Configure(backup.CreateSettings())),
            SyncJob sync => new SyncDirectoryJob(Configure(sync.CreateSettings())),
            _ => throw new NotSupportedException(job.GetType().Name)
        };
    }

    public static void WriteResult(Result result)
    {
        // Written aside and renamed, so the GUI never reads half a file
        var file = GetResultFile(result.JobId);
        File.WriteAllText(file + ".tmp", JsonConvert.SerializeObject(result));
        File.Move(file + ".tmp", file, true);
    }

    /// <summary>
    /// Copy the results of the runs outside the GUI that ended after the last known run into the jobs
    /// </summary>
    /// <returns>The results copied (the caller saves the settings and reports failures)</returns>
    public static List<(Job Job, Result Result)> MergeResults(AppSettings settings)
    {
        var res = new List<(Job, Result)>();
        foreach (var job in settings.Jobs) {
            var result = ReadResult(job.Id);
            if (result == null || (job.LastRun != null && result.EndedAt <= job.LastRun))
                continue;

            job.LastRun = result.EndedAt;
            job.LastResult = result.Outcome;
            job.LastRunAutomatic = true;
            res.Add((job, result));
        }
        return res;
    }

    /// <summary>
    /// The result of the last run of a job outside the GUI, null when there is none (or it is being written)
    /// </summary>
    public static Result? ReadResult(string jobId)
    {
        try {
            var file = GetResultFile(jobId);
            return File.Exists(file) ? JsonConvert.DeserializeObject<Result>(File.ReadAllText(file)) : null;
        } catch (Exception) {
            return null;
        }
    }

    /// <summary>
    /// Call an action (on any thread) when a result is written
    /// </summary>
    /// <returns>The watcher, to dispose; null when the folder cannot be watched</returns>
    public static IDisposable? WatchResults(Action changed)
    {
        try {
            var watcher = new FileSystemWatcher(Folder("scheduled"), "*.json");
            // Results are renamed into place
            watcher.Renamed += (_, _) => changed();
            watcher.Created += (_, _) => changed();
            watcher.EnableRaisingEvents = true;
            return watcher;
        } catch (Exception) {
            // Merged anyway when the job list is shown
            return null;
        }
    }

    /// <summary>
    /// Remove the files of a deleted job
    /// </summary>
    public static void DeleteFiles(string jobId)
    {
        foreach (var file in new[] { GetResultFile(jobId), GetLogFile(jobId) }) {
            try {
                File.Delete(file);
            } catch (IOException) {
            }
        }
    }
}
