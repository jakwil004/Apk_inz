using System;
using System.Collections.Generic;
using System.Text;

namespace Usterki.Infrastructure.Storage;

public sealed record StoredPhotoFile(
    Guid StorageId,
    bool IsTemporary,
    DateTime LastWriteTimeUtc,
    long Length);

public enum PhotoFileRemovalResult
{
    Skipped,
    WouldDelete,
    Deleted
}

public sealed class PhotoCleanupResult
{
    public int Scanned { get; internal set; }

    public int Referenced { get; internal set; }

    public int Eligible { get; internal set; }

    public int Deleted { get; internal set; }

    public int Failed { get; internal set; }

    public bool Busy { get; internal set; }
}