using System.IO.Compression;
using MpbkpuLib.Jobs;

namespace Mpbkpu.Actions;

public class BackupAction : BaseAction
{
    private Arguments? _pArgs;
    private readonly BackupJobSettings? _settings;

    /// <param name="settings">The settings of the job (a job of the GUI); null to take them from the arguments</param>
    public BackupAction(BackupJobSettings? settings = null)
    {
        _settings = settings;
    }

    public override async Task<bool> Run(Arguments pArgs)
    {
        _pArgs = pArgs;
        var settings = WithCommonSettings(_settings ?? new BackupJobSettings()
        {
            BackupType = pArgs.BackupType!.Value,

            Source = pArgs.SourcePath,
            SourceUser = pArgs.SourceUser,
            SourcePassword = pArgs.SourcePassword,
            SourceOauthSettings = pArgs.GetSourceOauthSettings(),

            Destinations = pArgs.GetDestinations(),

            SkipHashCheck = pArgs.SkipHashCheck,

            IncludeHiddenFiles = true,
            Exclude = pArgs.Exclude,
            RetryOnError = pArgs.RetryOnError ?? 3,
            FullBackupEveryDays = pArgs.FullBackupEveryDays ?? 0,
            KeepChains = pArgs.KeepChains ?? 0,
            Verify = pArgs.Verify,
            ParallelFiles = pArgs.ParallelFiles ?? 1,
            EncryptPassword = pArgs.Password,
            CompressionLevel = pArgs.CompressionLevel,
        }, pArgs);

        Console.WriteLine($"Type       : { settings.BackupType }");
        Console.Write("Compression: ");
        WriteEnabled(settings.CompressionLevel != CompressionLevel.NoCompression);
        Console.Write("Encryption : ");
        WriteEnabled(!string.IsNullOrEmpty(settings.EncryptPassword));
        Console.Write("Hash check : ");
        WriteEnabled(!settings.SkipHashCheck);
        Console.WriteLine($"Verify     : { settings.Verify }");
        Console.WriteLine();

        using var job = new BackupJob(settings);
        job.Step += OnStep;
        job.CopyBackup += OnCopyBackup;
        job.ConfirmBackup += OnConfirm;
        job.FileProgress += OnFileProgress;
        job.Progress += OnProgress;
        return Succeeded(await RunJob(job));
    }

    #region private operations
    private void OnStep(object sender, BackupJob.Steps step)
    {
        if (step == BackupJob.Steps.ReadSource)
            CanCancel = true;
        WriteStep(step switch
        {
            BackupJob.Steps.OpenDatabase => "Opening backup",
            BackupJob.Steps.ReadSource => "Reading source files",
            BackupJob.Steps.CalculateFilesToBackup => "Calculating files to backup",
            BackupJob.Steps.BackupFiles => "Backing up files",
            BackupJob.Steps.CopyDatabase => "Copying database file",
            BackupJob.Steps.DeleteOldBackups => "Deleting old backups",
            BackupJob.Steps.VerifyBackup => "Verifying backup",
            _ => step.ToString()
        });
    }

    private Task<bool> OnConfirm(object sender, BackupJob.ConfirmArgs e)
    {
        return Task.FromResult(_pArgs!.AlwaysYes ||
            Confirm($"Backup {e.FilesToBackup} files ({MpbkpuLib.Utility.String.BytesToString(e.BytesToBackup)})?{SpaceWarning(e)}",
                !e.NotEnoughSpace));
    }
    #endregion
}
