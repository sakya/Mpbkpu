using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MpbkpuLib.Utility;
using Newtonsoft.Json;

namespace MpbkpuLib.Settings;

/// <summary>
/// The settings of the GUI: its options and the jobs, whose secrets are in the OS secure storage next to the file.
/// The CLI reads them to run a job of the GUI (never writes them).
/// </summary>
public class AppSettings
{
    /// <summary>
    /// Folder of the settings, secrets, logs and results of the GUI
    /// </summary>
    public static string DefaultFolder { get; internal set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MpbkpuGUI");

    public static string DefaultFile => Path.Combine(DefaultFolder, "settings.json");

    /// <summary>
    /// Serializer settings of settings.json and of the job exports: type names are written, and read only for the
    /// types of the library (<see cref="SettingsBinder"/>)
    /// </summary>
    public static JsonSerializerSettings SerializerSettings(bool indented = false) => new()
    {
        TypeNameHandling = TypeNameHandling.Objects,
        SerializationBinder = new SettingsBinder(),
        NullValueHandling = NullValueHandling.Ignore,
        Formatting = indented ? Formatting.Indented : Formatting.None
    };

    public enum ThemeModes
    {
        /// <summary>
        /// Follow the theme of the operating system
        /// </summary>
        System,
        Light,
        Dark
    }

    public AppSettings()
    {
        Language = "en-US";
        Jobs = new List<Job>();
    }

    public string Language { get; set; }
    public ThemeModes Theme { get; set; } = ThemeModes.System;

    public enum AccentModes
    {
        /// <summary>
        /// Follow the accent color of the operating system (Mpbkpu blue when it reports none)
        /// </summary>
        System,
        Mpbkpu
    }

    public AccentModes Accent { get; set; } = AccentModes.System;
    /// <summary>
    /// Look for a new release on GitHub at startup
    /// </summary>
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>
    /// Send unhandled exceptions and crashes to the developers (<see cref="MpbkpuLib.Utility.ErrorReporting"/>)
    /// </summary>
    public bool SendErrorReports { get; set; } = true;
    public List<Job> Jobs { get; set; }

    public static async Task<AppSettings?> Load(string fileName)
    {
        await using var fs = new FileStream(fileName, FileMode.Open, FileAccess.Read);
        using var sr = new StreamReader(fs);
        var res = JsonConvert.DeserializeObject<AppSettings>(await sr.ReadToEndAsync(), SerializerSettings());
        if (res == null)
            return null;

        Dictionary<string, string> secrets;
        try {
            secrets = GetSecretStore(fileName).Load();
        } catch {
            // No secure storage (e.g. Linux without a keyring): secrets are not saved
            res.SecretStoreAvailable = false;
            secrets = new Dictionary<string, string>();
        }
        foreach (var job in res.Jobs)
            job.SetSecrets(secrets);
        return res;
    }

    /// <summary>
    /// False when the OS secure storage cannot be used: passwords cannot be remembered
    /// </summary>
    [JsonIgnore]
    public bool SecretStoreAvailable { get; private set; } = true;

    /// <summary>
    /// True if the settings file still contains plain-text secrets (they are removed by <see cref="Save"/>)
    /// </summary>
    [JsonIgnore]
    public bool HasLegacySecrets => Jobs.Any(j => j.HasLegacySecrets);

    public async Task Save(string fileName)
    {
        // Secrets go to the OS secure storage, never to the settings file
        var secrets = new Dictionary<string, string>();
        foreach (var job in Jobs)
            job.GetSecrets(secrets);
        if (SecretStoreAvailable) {
            try {
                GetSecretStore(fileName).Save(secrets);
            } catch {
                // No secure storage: the settings are saved anyway, without secrets
                SecretStoreAvailable = false;
            }
        }

        await using var fs = new FileStream(fileName, FileMode.Create, FileAccess.Write);
        await using var sw = new StreamWriter(fs);
        await sw.WriteAsync(JsonConvert.SerializeObject(this, SerializerSettings(true)));
    }

    private static SecretStore GetSecretStore(string settingsFileName)
    {
        return new SecretStore(Path.GetDirectoryName(Path.GetFullPath(settingsFileName))!, "secrets");
    }
}