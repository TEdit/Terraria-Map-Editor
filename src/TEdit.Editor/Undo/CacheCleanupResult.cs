namespace TEdit.Utility;

public readonly record struct CacheCleanupResult(int DeletedFileCount, long FreedBytes, int FailedFileCount)
{
    public static CacheCleanupResult operator +(CacheCleanupResult left, CacheCleanupResult right) =>
        new(left.DeletedFileCount + right.DeletedFileCount,
            left.FreedBytes + right.FreedBytes,
            left.FailedFileCount + right.FailedFileCount);
}
