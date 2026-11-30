using MpbkpuLib.Settings;
using Backup = MpbkpuLib.DataModel.Backup;

namespace Mpbkpu.Actions;

/// <summary>
/// Run a job of the GUI with its settings and the passwords it saved in the OS secure storage: no secret on the
/// command line. The settings of the GUI are only read; the result and the log path are written like the ones of the
/// scheduled runs, so the GUI shows the run (<see cref="JobRuns"/>).
/// </summary>
public class RunJobAction : IAction
{
    private BaseAction? _action;

    public DateTime? Started { get; set; }
    public DateTime? Completed { get; set; }
    public long? Bytes { get; set; }

    public bool UserCancelled() => _action?.UserCancelled() ?? false;

    public bool Cancel() => _action?.Cancel() ?? false;

    public async Task<bool> Run(Arguments pArgs)
    {
        if (!File.Exists(AppSettings.DefaultFile))
            return Fail($"No settings of the GUI in {AppSettings.DefaultFile}");
        var settings = await AppSettings.Load(AppSettings.DefaultFile);
        if (settings == null)
            return Fail($"Cannot read {AppSettings.DefaultFile}");

        Job job;
        try {
            job = JobRuns.FindJob(settings, pArgs.Job!);
        } catch (ArgumentException ex) {
            return Fail(ex.Message);
        }
        using var jobLock = JobRuns.TryLock(job.Id);
        if (jobLock == null)
            return Fail($"{job.Name} is already running");

        // The failures before the start are results too: the GUI reports them (scheduled runs have nobody to read them)
        var now = DateTime.Now;
        // A password given on the command line wins over the saved one
        if (job is BackupJob { Encrypted: true } backup) {
            if (!string.IsNullOrEmpty(pArgs.Password)) {
                backup.Password = pArgs.Password;
            } else if (string.IsNullOrEmpty(backup.Password)) {
                JobRuns.WriteResult(new JobRuns.Result(job.Id, now, now, Backup.Results.Error, null, PasswordNotSaved: true));
                return Fail($"The encryption password of {job.Name} is not saved: use -i or -p");
            }
        }
        if (job.GetPositionWithMissingSecret() is { } position) {
            JobRuns.WriteResult(new JobRuns.Result(job.Id, now, now, Backup.Results.Error, null,
                MissingSecret: position.MissingSecret, MissingSecretPath: position.FullPath));
            return Fail($"{position.MissingSecret} of {position.FullPath} is not saved: enter it in the settings of the job in the GUI");
        }

        // Without --log the run writes the log the GUI opens for the runs outside its window, with the steps of the job
        // (Info, like the GUI): the default level of the CLI (Warning) leaves a successful run with an empty log
        if (string.IsNullOrEmpty(pArgs.LogFile)) {
            pArgs.LogFile = JobRuns.GetLogFile(job.Id);
            File.Delete(pArgs.LogFile);
            if (pArgs.LogLevel > MpbkpuLib.Abstracts.BaseJobSettings.LogLevels.Info)
                pArgs.LogLevel = MpbkpuLib.Abstracts.BaseJobSettings.LogLevels.Info;
        }

        Console.WriteLine($"Job        : {job.Name}");
        _action = job switch
        {
            BackupJob b => new BackupAction(b.CreateSettings()),
            SyncJob s => new SyncAction(s.CreateSettings()),
            _ => throw new NotSupportedException(job.GetType().Name)
        };
        var started = DateTime.Now;
        var succeeded = await _action.Run(pArgs);
        Started = _action.Started;
        Completed = _action.Completed;
        Bytes = _action.Bytes;

        var res = _action.Result;
        var outcome = res?.Result ?? (_action.UserCancelled() ? Backup.Results.Cancelled :
            succeeded ? Backup.Results.Completed : Backup.Results.Error);
        JobRuns.WriteResult(new JobRuns.Result(job.Id, started, DateTime.Now, outcome, res?.ErrorMessage));
        return succeeded;
    }

    private static bool Fail(string message)
    {
        Console.ForegroundColor = Utility.Console.ErrorColor;
        Console.WriteLine($"ERROR: {message}");
        Console.ForegroundColor = Utility.Console.DefaultColor;
        return false;
    }
}
