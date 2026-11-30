using System;
using System.IO;
using System.Threading.Tasks;
using CmdLineArgsParser;
using Mpbkpu;
using Mpbkpu.Actions;
using MpbkpuLib.Settings;
using Backup = MpbkpuLib.DataModel.Backup;
using Newtonsoft.Json;
using NUnit.Framework;

namespace Tests;

/// <summary>
/// The jobs of the GUI in the library: settings.json and the CLI runjob action
/// </summary>
public class GuiJobs : BaseTest
{
    private const string SettingsFolder = "./Mpbkpu_Test/gui";
    private string _defaultFolder = string.Empty;

    [SetUp]
    public void UseTestSettingsFolder()
    {
        PrepareSourceDirectory();
        // Never the settings of the user
        _defaultFolder = AppSettings.DefaultFolder;
        AppSettings.DefaultFolder = Path.GetFullPath(SettingsFolder);
        if (Directory.Exists(SettingsFolder))
            Directory.Delete(SettingsFolder, true);
        Directory.CreateDirectory(SettingsFolder);
    }

    [TearDown]
    public void RestoreSettingsFolder()
    {
        AppSettings.DefaultFolder = _defaultFolder;
        CleanupDirectories();
        if (Directory.Exists(SettingsFolder))
            Directory.Delete(SettingsFolder, true);
    }

    [Test]
    public async Task SettingsWrittenByTheGuiAssemblyAreRead()
    {
        // The type names written before the jobs moved to the library
        File.WriteAllText(AppSettings.DefaultFile, """
            {
              "$type": "MpbkpuGUI.Models.AppSettings, mpbkpugui",
              "Language": "it-IT",
              "Jobs": [
                {
                  "$type": "MpbkpuGUI.Models.BackupJob, mpbkpugui",
                  "Id": "old",
                  "Name": "Old job",
                  "Source": { "$type": "MpbkpuGUI.Abstracts.Job+Position, mpbkpugui", "Type": 0, "Path": "C:\\data" },
                  "Destination": { "$type": "MpbkpuGUI.Abstracts.Job+Position, mpbkpugui", "Type": 0, "Path": "D:\\backup" },
                  "Schedule": { "$type": "MpbkpuGUI.Models.JobSchedule, mpbkpugui", "Enabled": true, "Days": [ 1 ] }
                }
              ]
            }
            """);

        var settings = await AppSettings.Load(AppSettings.DefaultFile);
        Assert.That(settings!.Language, Is.EqualTo("it-IT"));
        var job = settings.Jobs[0] as BackupJob;
        Assert.That(job, Is.Not.Null);
        Assert.That(job!.Source!.Path, Is.EqualTo(@"C:\data"));
        Assert.That(job.Schedule!.Days, Is.EqualTo(new[] { DayOfWeek.Monday }));

        // Saved with the names of the library, and read again
        await settings.Save(AppSettings.DefaultFile);
        Assert.That(File.ReadAllText(AppSettings.DefaultFile), Does.Not.Contain("mpbkpugui"));
        Assert.That((await AppSettings.Load(AppSettings.DefaultFile))!.Jobs[0].Name, Is.EqualTo("Old job"));
    }

    [Test]
    public void SettingsWithForeignTypesAreRefused()
    {
        File.WriteAllText(AppSettings.DefaultFile, """
            { "$type": "System.Version, System.Runtime", "Major": 1 }
            """);
        Assert.That(async () => await AppSettings.Load(AppSettings.DefaultFile), Throws.InstanceOf<JsonSerializationException>());
    }

    [Test]
    public async Task RunJobRunsAGuiJobWithItsSavedPassword()
    {
        var job = new BackupJob()
        {
            Name = "My documents",
            Type = Backup.BackupTypes.Full,
            Encrypted = true,
            RememberPassword = true,
            Password = "saved password",
            Source = new Job.Position() { Path = Path.GetFullPath(BackupSource) },
            Destination = new Job.Position() { Path = Path.GetFullPath(BackupDestination) }
        };
        await new AppSettings() { Jobs = { job } }.Save(AppSettings.DefaultFile);

        var args = new Parser().Parse<Arguments>(["runJob", "-j", "my documents", "-y"], out var errors);
        Assert.That(errors, Is.Empty);
        Assert.That(await new RunJobAction().Run(args), Is.True);

        Assert.That(File.Exists(Path.Combine(BackupDestination, "mpbkpu.db")), Is.True);
        Assert.That(JobRuns.ReadResult(job.Id)!.Outcome, Is.EqualTo(Backup.Results.Completed), "The GUI shows the run");
        Assert.That(File.ReadAllText(JobRuns.GetLogFile(job.Id)), Does.Contain("[INF]"), "The log the GUI opens has the steps");
        using var relock = JobRuns.TryLock(job.Id);
        Assert.That(relock, Is.Not.Null, "The lock is released");
    }
}
