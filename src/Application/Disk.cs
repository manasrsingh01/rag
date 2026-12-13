namespace LocalRag.Application;

public static class Disk
{
    /// <summary>Always left free. macOS and the databases misbehave when a disk is completely full.</summary>
    public const long Reserve = 2_000_000_000;

    /// <summary>Free space on the disk that holds a folder. The folder must exist.</summary>
    public static long Free(string folder) => new DriveInfo(Path.GetFullPath(folder)).AvailableFreeSpace;

    /// <exception cref="RagException">There is not enough space for this many bytes.</exception>
    public static void Require(string folder, long bytes)
    {
        if (Free(folder) < bytes + Reserve) throw new RagException("disk_full", retry: true);
    }
}
