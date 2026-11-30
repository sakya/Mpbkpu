using MpbkpuLib.Abstracts;

namespace MpbkpuLib.FileManagers;

/// <summary>
/// Local file system of Linux and macOS
/// </summary>
public class LocalFileSystemLinux : BaseLocalFileSystem
{
    // APFS and HFS+ volumes of macOS are case-insensitive unless formatted otherwise (rare)
    public override bool IsCaseSensitive => !OperatingSystem.IsMacOS();

    public override char PathSeparator => '/';

    protected override bool IsFileHidden(FileSystemInfo fileInfo)
    {
        return fileInfo.Name.StartsWith(".");
    }
}