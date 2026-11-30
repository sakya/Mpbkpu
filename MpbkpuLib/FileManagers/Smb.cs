using MpbkpuLib.Interfaces;
using SMBLibrary;
using SMBLibrary.Client;
using File = MpbkpuLib.DataModel.File;
using FileAttributes = SMBLibrary.FileAttributes;

namespace MpbkpuLib.FileManagers
{
    /// <summary>
    /// SMB 2/3 shares with SMBLibrary. Paths are smb://host/share/path; one connection per instance, opened at the
    /// first operation, with the shares connected once.
    /// </summary>
    public class Smb : IFileManager
    {
        public const string Scheme = "smb://";

        private readonly string _domainName;
        private readonly string _username;
        private readonly string _password;

        private SMB2Client? _client;
        private readonly Dictionary<string, ISMBFileStore> _shares = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _connectLock = new();

        public Smb(string domainName, string username, string password, string host)
        {
            _domainName = domainName;
            _username = username;
            _password = password;
            Host = host;
        }

        public void Dispose()
        {
            foreach (var share in _shares.Values) {
                try {
                    share.Disconnect();
                } catch {
                    // ignored
                }
            }
            _shares.Clear();
            if (_client == null)
                return;
            try {
                if (_client.IsConnected) {
                    _client.Logoff();
                    _client.Disconnect();
                }
            } catch {
                // ignored
            }
            _client = null;
        }

        public bool IsCaseSensitive => false;

        public string GetScheme()
        {
            return Scheme;
        }

        public char PathSeparator => '/';

        public bool CanOpenDatabase => false;

        // Files are written in blocks at increasing offsets: the size does not need to be known in advance
        public bool SupportCompression => true;

        public string CombinePath(params string[] paths)
        {
            return Utility.Files.CombinePath(PathSeparator, paths);
        }

        public string? Host { get; }

        public Task<StorageSpace?> GetSpace(string? path)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentNullException(path);

            var location = GetLocation(path);
            if (location.Share.Length == 0)
                return Task.FromResult<StorageSpace?>(null);
            var status = GetShare(location.Share).GetFileSystemInformation(out var info, FileSystemInformationClass.FileFsFullSizeInformation);
            if (status != NTStatus.STATUS_SUCCESS || info is not FileFsFullSizeInformation size)
                return Task.FromResult<StorageSpace?>(null);
            var unit = (long)size.SectorsPerAllocationUnit * size.BytesPerSector;
            return Task.FromResult<StorageSpace?>(new StorageSpace(size.CallerAvailableAllocationUnits * unit, size.TotalAllocationUnits * unit));
        }

        public Task<File> GetFileInfo(string? path)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentNullException(path);

            var info = GetInfo(path);
            if (info is not { IsDirectory: false })
                throw new FileNotFoundException($"File {path} not found", path);
            Utility.Files.GetParent(PathSeparator, path, out var name);
            return Task.FromResult(ToFile(path, name ?? path, false, info.EndOfFile, info.CreationTime, info.LastWriteTime, info.FileAttributes));
        }

        public async IAsyncEnumerable<File> GetDirectoryContent(string? path, bool includeHidden = true)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentNullException(path);

            var location = GetLocation(path);
            if (location.Share.Length == 0) {
                // The shares of the host
                var shares = GetClient().ListShares(out var listStatus);
                Check(listStatus, $"Cannot list the shares of {Host}");
                foreach (var share in shares)
                    yield return ToFile(CombinePath(path, share), share, true, 0, null, null, 0);
                yield break;
            }

            var store = GetShare(location.Share);
            var handle = Open(store, location, AccessMask.GENERIC_READ, CreateDisposition.FILE_OPEN,
                CreateOptions.FILE_DIRECTORY_FILE, path, true);
            List<QueryDirectoryFileInformation> entries;
            try {
                var status = store.QueryDirectory(out entries, handle, "*", FileInformationClass.FileDirectoryInformation);
                if (status is not (NTStatus.STATUS_SUCCESS or NTStatus.STATUS_NO_MORE_FILES))
                    Check(status, $"Cannot read folder {path}");
            } finally {
                store.CloseFile(handle);
            }

            foreach (var entry in entries.OfType<FileDirectoryInformation>()) {
                if (entry.FileName is "." or "..")
                    continue;
                var directory = (entry.FileAttributes & FileAttributes.Directory) != 0;
                // Full paths keep the form of the given path, so relative paths can be computed
                var file = ToFile(CombinePath(path, entry.FileName), entry.FileName, directory, entry.EndOfFile,
                    entry.CreationTime, entry.LastWriteTime, entry.FileAttributes);
                if (includeHidden || !file.Hidden)
                    yield return file;
            }
            await Task.CompletedTask;
        }

        public Task<bool> CreateDirectory(string? path)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentNullException(path);

            var existing = GetInfo(path);
            if (existing != null) {
                if (existing.IsDirectory)
                    return Task.FromResult(true);
                throw new IOException($"A file named {path} already exists");
            }

            var location = GetLocation(path);
            var store = GetShare(location.Share);
            var handle = Open(store, location, AccessMask.GENERIC_WRITE | AccessMask.SYNCHRONIZE, CreateDisposition.FILE_CREATE,
                CreateOptions.FILE_DIRECTORY_FILE, path, true, FileAttributes.Directory);
            store.CloseFile(handle);
            return Task.FromResult(true);
        }

        public async Task<bool> DeleteDirectory(string? path)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentNullException(path);

            if (GetInfo(path) is not { IsDirectory: true })
                throw new DirectoryNotFoundException($"Folder {path} not found");

            // SMB deletes only empty folders
            await foreach (var child in GetDirectoryContent(path)) {
                if (child.Type == File.FileTyes.Directory)
                    await DeleteDirectory(child.FullPath);
                else
                    await DeleteFile(child.FullPath);
            }
            Delete(path, CreateOptions.FILE_DIRECTORY_FILE, true);
            return true;
        }

        public Task<bool> DeleteFile(string? path)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentNullException(path);

            Delete(path, CreateOptions.FILE_NON_DIRECTORY_FILE, false);
            return Task.FromResult(true);
        }

        public Task<bool> DirectoryExists(string? path)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentNullException(path);

            return Task.FromResult(GetInfo(path)?.IsDirectory == true);
        }

        public Task<bool> FileExists(string? path)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentNullException(path);

            return Task.FromResult(GetInfo(path) is { IsDirectory: false });
        }

        public Task<FileSystemStream> OpenFile(string? filePath, bool write = false, long? size = null, DateTime? lastModified = null)
        {
            if (string.IsNullOrEmpty(filePath))
                throw new ArgumentNullException(filePath);

            var location = GetLocation(filePath);
            var store = GetShare(location.Share);
            if (!write) {
                var info = GetInfo(filePath);
                if (info is not { IsDirectory: false })
                    throw new FileNotFoundException($"File {filePath} not found", filePath);
                var readHandle = Open(store, location, AccessMask.GENERIC_READ | AccessMask.SYNCHRONIZE, CreateDisposition.FILE_OPEN,
                    CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, filePath, false);
                return Task.FromResult(new FileSystemStream(this, new SmbStream(store, readHandle, false, info.EndOfFile)));
            }

            // Created, or truncated when it exists
            var handle = Open(store, location, AccessMask.GENERIC_WRITE | AccessMask.SYNCHRONIZE, CreateDisposition.FILE_OVERWRITE_IF,
                CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, filePath, true);
            return Task.FromResult(new FileSystemStream(this, new SmbStream(store, handle, true, 0)));
        }

        public Task RenameFile(string? filePath, string? newName)
        {
            if (string.IsNullOrEmpty(filePath))
                throw new ArgumentNullException(filePath);
            if (string.IsNullOrEmpty(newName))
                throw new ArgumentNullException(newName);
            if (newName.Contains(PathSeparator))
                throw new ArgumentException($"The new name cannot contain '{PathSeparator}'", newName);

            if (GetInfo(filePath) is not { IsDirectory: false })
                throw new FileNotFoundException($"File {filePath} not found", filePath);
            var parentPath = Utility.Files.GetParent(PathSeparator, filePath, out _);
            var target = CombinePath(parentPath, newName);
            if (GetInfo(target) != null)
                throw new IOException($"A file named {newName} already exists");

            var location = GetLocation(filePath);
            var store = GetShare(location.Share);
            var handle = Open(store, location, AccessMask.DELETE | AccessMask.SYNCHRONIZE, CreateDisposition.FILE_OPEN,
                CreateOptions.FILE_NON_DIRECTORY_FILE, filePath, false);
            try {
                // The new name is a path from the root of the share
                Check(store.SetFileInformation(handle, new FileRenameInformationType2()
                {
                    FileName = GetLocation(target).Path,
                    ReplaceIfExists = false
                }), $"Cannot rename {filePath} to {newName}");
            } finally {
                store.CloseFile(handle);
            }
            return Task.CompletedTask;
        }

        public Task<bool> CloseFile(Stream stream)
        {
            stream.Close();
            return Task.FromResult(true);
        }

        /// <summary>
        /// SMB dates are FILETIME values (UTC): a date without kind is UTC, a local one is converted
        /// </summary>
        public static DateTime? ToUtc(DateTime? date)
        {
            return date?.Kind switch
            {
                null => null,
                DateTimeKind.Local => date.Value.ToUniversalTime(),
                _ => DateTime.SpecifyKind(date.Value, DateTimeKind.Utc)
            };
        }

        #region private operations
        /// <summary>
        /// A path split into the share and the path inside it (with '\' separators, no leading separator)
        /// </summary>
        internal record Location(string Share, string Path);

        internal Location GetLocation(string path)
        {
            // host/share/path
            var parts = Utility.Files.GetPath(PathSeparator, Scheme, path).Trim(PathSeparator)
                .Split(PathSeparator, 3, StringSplitOptions.RemoveEmptyEntries);
            return new Location(parts.Length > 1 ? parts[1] : string.Empty,
                parts.Length > 2 ? parts[2].Trim(PathSeparator).Replace(PathSeparator, '\\') : string.Empty);
        }

        private SMB2Client GetClient()
        {
            lock (_connectLock) {
                if (_client is { IsConnected: true })
                    return _client;

                if (string.IsNullOrEmpty(Host))
                    throw new Exception($"{nameof(Host)} cannot be empty");
                _shares.Clear();
                var client = new SMB2Client();
                if (!client.Connect(Host, SMBTransportType.DirectTCPTransport))
                    throw new IOException($"Cannot connect to {Host}");
                var status = client.Login(_domainName, _username, _password);
                if (status != NTStatus.STATUS_SUCCESS) {
                    client.Disconnect();
                    throw new IOException($"Login to {Host} failed: {status}");
                }
                _client = client;
                return client;
            }
        }

        private ISMBFileStore GetShare(string share)
        {
            if (share.Length == 0)
                throw new ArgumentException("The path has no share");
            var client = GetClient();
            lock (_connectLock) {
                if (_shares.TryGetValue(share, out var store))
                    return store;
                store = client.TreeConnect(share, out var status);
                Check(status, $"Cannot open the share {share} of {Host}");
                _shares[share] = store;
                return store;
            }
        }

        /// <summary>
        /// Open a file or a folder; a missing path throws <see cref="FileNotFoundException"/> or
        /// <see cref="DirectoryNotFoundException"/>
        /// </summary>
        /// <param name="directoryError">True when a missing path is reported as a folder</param>
        private static object Open(ISMBFileStore store, Location location, AccessMask access, CreateDisposition disposition,
            CreateOptions options, string path, bool directoryError, FileAttributes attributes = FileAttributes.Normal)
        {
            var status = store.CreateFile(out var handle, out _, location.Path, access, attributes,
                ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete, disposition, options, null);
            if (IsNotFound(status)) {
                if (directoryError)
                    throw new DirectoryNotFoundException($"Folder {path} not found");
                throw new FileNotFoundException($"File {path} not found", path);
            }
            Check(status, $"Cannot open {path}");
            return handle;
        }

        /// <summary>
        /// Information of a file or a folder, null when it does not exist
        /// </summary>
        private FileNetworkOpenInformation? GetInfo(string path)
        {
            var location = GetLocation(path);
            if (location.Share.Length == 0) {
                // The host: a folder holding the shares
                GetClient();
                return new FileNetworkOpenInformation() { FileAttributes = FileAttributes.Directory };
            }

            var store = GetShare(location.Share);
            var status = store.CreateFile(out var handle, out _, location.Path, AccessMask.GENERIC_READ | AccessMask.SYNCHRONIZE,
                FileAttributes.Normal, ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete, CreateDisposition.FILE_OPEN, 0, null);
            if (IsNotFound(status))
                return null;
            Check(status, $"Cannot read {path}");
            try {
                Check(store.GetFileInformation(out var info, handle, FileInformationClass.FileNetworkOpenInformation), $"Cannot read {path}");
                return (FileNetworkOpenInformation)info;
            } finally {
                store.CloseFile(handle);
            }
        }

        private void Delete(string path, CreateOptions options, bool directory)
        {
            var location = GetLocation(path);
            var store = GetShare(location.Share);
            var handle = Open(store, location, AccessMask.DELETE | AccessMask.SYNCHRONIZE, CreateDisposition.FILE_OPEN, options, path, directory);
            try {
                Check(store.SetFileInformation(handle, new FileDispositionInformation() { DeletePending = true }), $"Cannot delete {path}");
            } finally {
                store.CloseFile(handle);
            }
        }

        private static bool IsNotFound(NTStatus status)
        {
            return status is NTStatus.STATUS_OBJECT_NAME_NOT_FOUND or NTStatus.STATUS_OBJECT_PATH_NOT_FOUND or NTStatus.STATUS_NOT_FOUND;
        }

        private static void Check(NTStatus status, string message)
        {
            if (status != NTStatus.STATUS_SUCCESS)
                throw new IOException($"{message}: {status}");
        }

        private static File ToFile(string path, string name, bool directory, long size, DateTime? created, DateTime? lastModified,
            FileAttributes attributes)
        {
            return new File()
            {
                FullPath = path,
                Name = name,
                Type = directory ? File.FileTyes.Directory : File.FileTyes.File,
                Size = directory ? 0 : size,
                Created = ToUtc(created),
                LastModified = ToUtc(lastModified),
                Hidden = (attributes & FileAttributes.Hidden) != 0
            };
        }
        #endregion

        /// <summary>
        /// A file opened on a share, read or written in order in blocks of the size negotiated with the server
        /// </summary>
        private class SmbStream : Stream
        {
            private readonly ISMBFileStore _store;
            private object? _handle;
            private readonly bool _write;
            private readonly long _length;
            private long _position;

            public SmbStream(ISMBFileStore store, object handle, bool write, long length)
            {
                _store = store;
                _handle = handle;
                _write = write;
                _length = length;
            }

            public override bool CanRead => !_write;
            public override bool CanSeek => false;
            public override bool CanWrite => _write;
            public override long Length => _write ? _position : _length;

            public override long Position
            {
                get => _position;
                set => throw new NotSupportedException();
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (_write)
                    throw new NotSupportedException();
                count = (int)Math.Min(count, _store.MaxReadSize);
                if (count == 0)
                    return 0;
                var status = _store.ReadFile(out var data, Handle, _position, count);
                if (status == NTStatus.STATUS_END_OF_FILE)
                    return 0;
                Check(status, "Read failed");
                Buffer.BlockCopy(data, 0, buffer, offset, data.Length);
                _position += data.Length;
                return data.Length;
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                if (!_write)
                    throw new NotSupportedException();
                var max = (int)_store.MaxWriteSize;
                while (count > 0) {
                    var chunk = new byte[Math.Min(count, max)];
                    Buffer.BlockCopy(buffer, offset, chunk, 0, chunk.Length);
                    Check(_store.WriteFile(out var written, Handle, _position, chunk), "Write failed");
                    if (written <= 0)
                        throw new IOException("Write failed: no bytes written");
                    _position += written;
                    offset += written;
                    count -= written;
                }
            }

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            private object Handle => _handle ?? throw new ObjectDisposedException(nameof(SmbStream));

            protected override void Dispose(bool disposing)
            {
                if (_handle != null) {
                    _store.CloseFile(_handle);
                    _handle = null;
                }
                base.Dispose(disposing);
            }
        }
    }
}
