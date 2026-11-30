using System.IO.Compression;
using MpbkpuLib.DataModel;
using MpbkpuLib.FileManagers;
using MpbkpuLib.Interfaces;
using MpbkpuLib.Jobs;
using MpbkpuLib.Utility;
using File = MpbkpuLib.DataModel.File;

namespace MpbkpuLib.Abstracts;

public abstract class BaseJob : IDisposable
{
    #region region classes
    public class ProgressHandlerArgs : EventArgs
    {
        public ProgressHandlerArgs(int file, int totalFiles, long bytes, long totalBytes, TimeSpan? eta)
        {
            File = file;
            TotalFiles = totalFiles;
            Bytes = bytes;
            TotalBytes = totalBytes;
            Eta = eta;
        }
        public int File { get; set; }
        public int TotalFiles { get; set; }
        public long Bytes { get; set; }
        public long TotalBytes { get; set; }
        /// <summary>
        /// Time left, null while it cannot be estimated
        /// </summary>
        public TimeSpan? Eta { get; set; }

        /// <summary>
        /// Percentage done: by bytes, or by files when there are no bytes (empty files, directories)
        /// </summary>
        public double Percentage =>
            TotalBytes > 0 ? Bytes * 100.0 / TotalBytes :
            TotalFiles > 0 ? File * 100.0 / TotalFiles : 100;
    }
    #endregion

    #region private members
    private StreamWriter? _logWriter;
    private readonly object _logLock = new();
    /// <summary>
    /// The destination of the synchronization
    /// </summary>
    protected IFileManager? BackupFm;
    protected string? BackupPath;
    /// <summary>
    /// The destinations of the backups, opened by <see cref="OpenBackupDestinations"/>
    /// </summary>
    protected DestinationSet? BackupDestinations;
    /// <summary>
    /// Relative paths of the directories that could not be read by <see cref="ReadPathContent"/>
    /// </summary>
    protected readonly List<string> UnreadableDirectories = new();
    #endregion

    #region delegates

    public delegate void LogHandler(object sender, BaseJobSettings.LogLevels level, string message);

    /// <summary>
    /// Emitted when a log message is added to the log
    /// </summary>
    public event LogHandler? LogEmitted;

    /// <param name="destinationId">The <see cref="BackupDestination.Id"/> of the destination, null for the destination of
    /// a synchronization</param>
    public delegate void SpaceHandler(object sender, string? destinationId, StorageSpace space);
    /// <summary>
    /// Emitted with the space of a destination: read at the start and at the end of the job, estimated in between
    /// </summary>
    public event SpaceHandler? SpaceChanged;

    public delegate void OpenBackupHandler(object sender, long bytes, long totalBytes);
    public event OpenBackupHandler? OpenBackup;
    public event OpenBackupHandler? CopyBackup;

    public delegate void FileCompletedHandler(object sender, string filePath);
    /// <summary>
    /// Emitted when the copy of a file reported by the job's FileProgress ends, also when it failed or was cancelled
    /// </summary>
    public event FileCompletedHandler? FileCompleted;
    #endregion

    protected BaseJob(BaseJobSettings? settings)
    {
        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        // Open the log file
        if (!string.IsNullOrEmpty(Settings.LogFile)) {
            _logWriter = new StreamWriter(Settings.LogFile, false, System.Text.Encoding.UTF8);
        }
    }

    #region properties
    public BaseJobSettings Settings { get; private set; }
    #endregion

    /// <summary>
    /// Base of the confirmation arguments of the jobs that write files: the free space of the destinations
    /// </summary>
    public class SpaceConfirmArgs : EventArgs
    {
        /// <summary>
        /// Free bytes of the destinations, null when a destination cannot report its space
        /// </summary>
        public long? AvailableBytes { get; set; }
        /// <summary>
        /// Bytes the job will write, less the ones it will delete (compression is not estimated)
        /// </summary>
        public long NeededBytes { get; set; }
        public bool NotEnoughSpace => AvailableBytes < NeededBytes;
    }

    /// <summary>
    /// Set the free space in the confirmation arguments, with a warning when it is not enough
    /// </summary>
    protected void CheckSpace(SpaceConfirmArgs args, long? availableBytes, long neededBytes)
    {
        args.AvailableBytes = availableBytes;
        args.NeededBytes = neededBytes;
        if (args.NotEnoughSpace)
            LogWarning($"The destinations have {Utility.String.BytesToString(availableBytes!.Value)} free, " +
                       $"{Utility.String.BytesToString(neededBytes)} to write");
    }

    /// <summary>
    /// Estimated free bytes of the destination (<see cref="BackupFm"/>), null when unknown
    /// </summary>
    protected long? DestinationAvailableBytes => _space.Current?.Available;

    private readonly SpaceEstimate _space = new();

    /// <summary>
    /// Read the space of the destination (<see cref="BackupFm"/>). Never fails the job.
    /// </summary>
    protected async Task ReadDestinationSpace()
    {
        if (BackupFm == null || string.IsNullOrEmpty(BackupPath))
            return;
        await ReadSpace(_space, BackupFm, BackupPath);
        OnSpaceChanged(null, _space.Current);
    }

    /// <summary>
    /// Read the space of a destination into <paramref name="space"/>. Never fails the job.
    /// </summary>
    protected async Task ReadSpace(SpaceEstimate space, IFileManager fm, string path)
    {
        try {
            await space.Read(fm, path);
        } catch (Exception ex) {
            LogWarning($"Cannot read the space of the destination: {ex.Message}");
        }
    }

    /// <summary>
    /// Raise <see cref="SpaceChanged"/> when the space is known
    /// </summary>
    protected void OnSpaceChanged(string? destinationId, StorageSpace? space)
    {
        if (space != null)
            SpaceChanged?.Invoke(this, destinationId, space);
    }

    /// <summary>
    /// Update the estimated space of the destination after writing (or deleting, with negative bytes)
    /// </summary>
    protected void DestinationSpaceUsed(long bytes)
    {
        _space.Used(bytes);
        OnSpaceChanged(null, _space.Current);
    }

    public virtual void Dispose()
    {
        BackupFm?.Dispose();
        BackupDestinations?.Dispose();
        // The log file stays locked until it is closed; later log lines go to the console only
        lock (_logLock) {
            _logWriter?.Dispose();
            _logWriter = null;
        }
    }

    /// <summary>
    /// Run the job
    /// </summary>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/></param>
    /// <returns>True on success</returns>
    public abstract Task<BaseJobResult> Run(CancellationToken cancellationToken);

    /// <summary>
    /// Validate the job settings
    /// </summary>
    protected abstract void ValidateSettings();

    /// <summary>
    /// The file manager and the full path of a backup item, in the destination holding its volume
    /// </summary>
    /// <param name="item">The <see cref="BackupItem"/>, with its <see cref="BackupItem.Backup"/> and <see cref="BackupItem.Volume"/></param>
    /// <exception cref="MissingDestinationException">The destination of the item has not been given to the job</exception>
    protected (IFileManager Fm, string Path) GetBackupItemLocation(BackupItem? item)
    {
        if (BackupDestinations == null)
            throw new Exception("Backup destinations not opened");
        if (item == null)
            throw new ArgumentNullException(nameof(item));
        if (item.Backup == null)
            throw new ArgumentException("The item must contain Backup information", nameof(item));
        if (item.Volume == null)
            throw new ArgumentException("The item must contain Volume information", nameof(item));

        var entry = BackupDestinations.GetEntry(item.Volume);
        return (entry.Fm, entry.Fm.CombinePath(entry.Path, item.Backup.Guid, item.Volume.Name!, item.Name!));
    }

    /// <summary>
    /// Open the destinations of the backups (<see cref="BackupDestinations"/>) and the newest copy of the database
    /// </summary>
    protected async Task<BackupFile.OpenResult> OpenBackupDestinations(IEnumerable<BackupDestination> destinations, bool create,
        CancellationToken? token)
    {
        return await CreateBackupDestinations(destinations).OpenDatabase(Settings.EncryptPassword, create, OnOpenBackup, token);
    }

    /// <summary>
    /// Create the file managers of the destinations of the backups (<see cref="BackupDestinations"/>)
    /// </summary>
    protected DestinationSet CreateBackupDestinations(IEnumerable<BackupDestination> destinations)
    {
        BackupDestinations?.Dispose();
        return BackupDestinations = new DestinationSet(destinations);
    }

    /// <summary>
    /// Write the database to every destination of <see cref="BackupDestinations"/>. With more than one destination a
    /// failure is only a warning, as long as one destination holds the new database.
    /// </summary>
    /// <returns>False when the database could not be written to some destinations</returns>
    protected async Task<bool> SaveDatabaseToDestinations(string localDbPath)
    {
        if (BackupDestinations == null)
            throw new Exception("Backup destinations not opened");

        var entries = BackupDestinations.Entries;
        var failed = 0;
        Exception? lastError = null;
        foreach (var entry in entries) {
            try {
                await BackupFile.SaveBackupFile(localDbPath, entry.Fm, entry.Path, Settings.EncryptPassword, OnCopyBackup);
            } catch (Exception ex) when (entries.Count > 1) {
                LogWarning($"Cannot copy the database to {DestinationSet.MaskedPath(entry)}: {ex.Message}");
                failed++;
                lastError = ex;
            }
        }

        if (failed == entries.Count)
            throw new Exception("Cannot copy the database to any destination", lastError);
        return failed == 0;
    }

    protected void OnOpenBackup(long bytes, long totalBytes)
    {
        OpenBackup?.Invoke(this, bytes, totalBytes);
    }

    protected void OnCopyBackup(long bytes, long totalBytes)
    {
        CopyBackup?.Invoke(this, bytes, totalBytes);
    }

    protected void OnFileCompleted(string filePath)
    {
        FileCompleted?.Invoke(this, filePath);
    }

    /// <summary>
    /// Read content of a directory
    /// </summary>
    /// <param name="bkpFile">The <see cref="BackupFile"/> the information are saved</param>
    /// <param name="fileManager">The <see cref="IFileManager"/> to use to access <see cref="rootPath"/></param>
    /// <param name="rootPath">The path to read content</param>
    /// <param name="includeHiddenFiles">If set to true also hidden files are included</param>
    /// <param name="defaultAction">The <see cref="DataModel.File"/> default action</param>
    /// <param name="token">The <see cref="CancellationToken"/></param>
    /// <param name="exclude">Files and directories to skip (see <see cref="IsExcluded"/>)</param>
    /// <returns></returns>
    /// <exception cref="ArgumentNullException"></exception>
    protected Task<bool> ReadPathContent(BackupFile? bkpFile, IFileManager? fileManager, string? rootPath,
        bool includeHiddenFiles,
        File.FileActions defaultAction,
        CancellationToken? token,
        IReadOnlyCollection<string>? exclude = null)
    {
        // Local file systems return absolute paths: the root must be absolute too to compute relative paths
        if (fileManager is BaseLocalFileSystem && !string.IsNullOrEmpty(rootPath))
            rootPath = Path.GetFullPath(rootPath);
        return ReadPathContent(bkpFile, fileManager, rootPath, rootPath, includeHiddenFiles, defaultAction, token, exclude);
    }

    /// <summary>
    /// Check if a relative path matches one of the exclude patterns.
    /// A pattern (wildcards * and ?, case-insensitive, '/' or '' as separator) is matched against the relative path
    /// and against the file name: "bin", "*.tmp" and "docs/old" are all valid.
    /// </summary>
    protected static bool IsExcluded(string? relativePath, char pathSeparator, IReadOnlyCollection<string>? exclude)
    {
        if (string.IsNullOrEmpty(relativePath) || exclude == null || exclude.Count == 0)
            return false;

        var path = ToPortablePath(relativePath, pathSeparator);
        var name = path[(path.LastIndexOf('/') + 1)..];
        return exclude
            .Select(e => e.Replace('\\', '/').Trim('/'))
            .Where(e => e.Length > 0)
            .Any(e => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(e, path) ||
                      System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(e, name));
    }

    /// <summary>
    /// <see cref="IsExcluded"/> for an item of a list that is not read folder by folder (the items of a backup): the
    /// content of an excluded directory is excluded too
    /// </summary>
    protected static bool IsExcludedWithParents(string? relativePath, char pathSeparator, IReadOnlyCollection<string>? exclude)
    {
        if (string.IsNullOrEmpty(relativePath) || exclude == null || exclude.Count == 0)
            return false;

        var parts = ToPortablePath(relativePath, pathSeparator).Split('/');
        for (var i = 1; i <= parts.Length; i++) {
            if (IsExcluded(string.Join('/', parts[..i]), '/', exclude))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Convert a relative path to use '/' as separator, to compare paths of different file managers
    /// </summary>
    protected static string ToPortablePath(string relativePath, char pathSeparator)
    {
        return relativePath.Replace(pathSeparator, '/').Trim('/');
    }

    private static readonly System.Text.RegularExpressions.Regex UrlCredentials = new(
        @"(\b\w+://[^:/@\s""]+:)[^@\s""]+@|(\b(?:mega|mediafire)://[^:/\s""]+:)[^/\s""]+",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// Hide the passwords written in paths like ftp://user:password@host or mega://user:password/path
    /// </summary>
    public static string MaskCredentials(string text)
    {
        return UrlCredentials.Replace(text, m => m.Groups[1].Success ? $"{m.Groups[1].Value}***@" : $"{m.Groups[2].Value}***");
    }

    /// <summary>
    /// The job settings as JSON, safe to log or save: passwords are never included
    /// </summary>
    protected string SerializeSettings()
    {
        return MaskCredentials(Newtonsoft.Json.JsonConvert.SerializeObject(Settings, Newtonsoft.Json.Formatting.Indented));
    }

    protected void LogDebug(string message)
    {
        Log(BaseJobSettings.LogLevels.Debug, message);
    }

    protected  void LogInfo(string message)
    {
        Log(BaseJobSettings.LogLevels.Info, message);
    }

    protected  void LogWarning(string message)
    {
        Log(BaseJobSettings.LogLevels.Warning, message);
    }

    protected  void LogError(string message)
    {
        Log(BaseJobSettings.LogLevels.Error, message);
    }

    protected void LogError(Exception exception)
    {
        var ex = exception;
        while (ex != null) {
            LogError(ex.Message);
            if (!string.IsNullOrEmpty(ex.StackTrace))
                LogError(ex.StackTrace);
            ex = ex.InnerException;
        }
    }

    /// <summary>
    /// Log a message
    /// </summary>
    /// <param name="level">The <see cref="BaseJobSettings.LogLevels"/></param>
    /// <param name="message">The message to log</param>
    protected void Log(BaseJobSettings.LogLevels level, string message)
    {
        if (level < Settings.LogLevel)
            return;

        var levelStr = string.Empty;
        var color = ConsoleColor.Gray;

        switch (level) {
            case BaseJobSettings.LogLevels.Debug:
                levelStr = "DBG";
                color = ConsoleColor.DarkGray;
                break;
            case BaseJobSettings.LogLevels.Info:
                levelStr = "INF";
                color = ConsoleColor.White;
                break;
            case BaseJobSettings.LogLevels.Warning:
                levelStr = "WRN";
                color = ConsoleColor.Yellow;
                break;
            case BaseJobSettings.LogLevels.Error:
                levelStr = "ERR";
                color = ConsoleColor.Red;
                break;
        }
        var logLine = $"[{DateTime.Now.ToString("yyyyMMdd HH:mm:ss.fff")}][{levelStr}] {message}";

        // Jobs log from concurrent tasks
        lock (_logLock) {
            if (_logWriter != null) {
                _logWriter.WriteLine(logLine);
                _logWriter.Flush();
            }

            if (Settings.LogToConsole) {
                Console.ForegroundColor = color;
                Console.WriteLine(logLine);
                Console.ResetColor();
            }

            LogEmitted?.Invoke(this, level, message);
        }
    }

    private async Task<bool> ReadPathContent(BackupFile? bkpFile, IFileManager? fileManager, string? rootPath,
        string? path, bool includeHiddenFiles,
        File.FileActions defaultAction,
        CancellationToken? token,
        IReadOnlyCollection<string>? exclude)
    {
        if (bkpFile == null)
            throw new ArgumentNullException(nameof(bkpFile));
        if (fileManager == null)
            throw new ArgumentNullException(nameof(fileManager));
        if (string.IsNullOrEmpty(rootPath))
            throw new ArgumentNullException(nameof(rootPath));
        if (string.IsNullOrEmpty(path))
            throw new ArgumentNullException(nameof(path));

        if (token?.IsCancellationRequested == true)
            return true;

        if (!rootPath.EndsWith(fileManager.PathSeparator))
            rootPath = $"{rootPath}{fileManager.PathSeparator}";
        LogDebug($"  {path}");
        await foreach (var file in fileManager.GetDirectoryContent(path, includeHiddenFiles)) {
            if (token?.IsCancellationRequested == true)
                return true;

            if (file.Type == File.FileTyes.Directory)
                file.Size = 0;
            file.FileAction = defaultAction;
            file.RootPath = rootPath;
            file.RelativePath = file.FullPath?.Substring(file.RootPath.Length);
            if (IsExcluded(file.RelativePath, fileManager.PathSeparator, exclude)) {
                LogDebug($"  Excluded {file.FullPath}");
                continue;
            }
            bkpFile.Files.Add(file);
            if (file.Type == File.FileTyes.Directory) {
                try {
                    await ReadPathContent(bkpFile, fileManager, rootPath, file.FullPath, includeHiddenFiles, defaultAction, token, exclude);
                } catch (Exception ex) when (ex is UnauthorizedAccessException or DirectoryNotFoundException) {
                    // A single unreadable directory must not abort the whole job
                    LogWarning($"Cannot read directory {file.FullPath}: {ex.Message}");
                    UnreadableDirectories.Add(file.RelativePath!);
                }
            }
        }
        return true;
    }

    /// <summary>
    /// Check if a relative path is inside a directory that could not be read
    /// </summary>
    protected bool IsInUnreadableDirectory(string? relativePath, char pathSeparator)
    {
        return relativePath != null &&
               UnreadableDirectories.Any(d => relativePath.StartsWith($"{d}{pathSeparator}", StringComparison.Ordinal));
    }

    /// <summary>
    /// Delete a directory and its content (not all the file managers delete non empty directories)
    /// </summary>
    protected static async Task DeleteDirectoryRecursive(IFileManager fm, string path)
    {
        var children = new List<File>();
        await foreach (var child in fm.GetDirectoryContent(path)) {
            children.Add(child);
        }
        foreach (var child in children) {
            if (child.Type == File.FileTyes.Directory)
                await DeleteDirectoryRecursive(fm, child.FullPath!);
            else
                await fm.DeleteFile(child.FullPath);
        }
        await fm.DeleteDirectory(path);
    }

    /// <summary>
    /// Delete a file if it exists, logging a warning on failure
    /// </summary>
    protected async Task TryDeleteFile(IFileManager fm, string path)
    {
        try {
            if (await fm.FileExists(path))
                await fm.DeleteFile(path);
        } catch (Exception ex) {
            LogWarning($"Cannot delete {path}: {ex.Message}");
        }
    }

    /// <summary>
    /// Start the time-left estimate of a job phase. Deletions pass 0 bytes: their cost does not depend on the size.
    /// </summary>
    /// <param name="totalBytes">Total bytes of the phase</param>
    /// <param name="totalItems">Total items of the phase</param>
    /// <param name="fileManagers">The file managers used by the phase: remote ones have a higher cost per item</param>
    protected static EtaEstimator StartEta(long totalBytes, long totalItems, params IFileManager?[] fileManagers)
    {
        var remote = fileManagers.Any(fm => fm is not null and not BaseLocalFileSystem);
        return new EtaEstimator(totalBytes, totalItems, remote ? EtaEstimator.RemoteItemCost : EtaEstimator.LocalItemCost);
    }
}