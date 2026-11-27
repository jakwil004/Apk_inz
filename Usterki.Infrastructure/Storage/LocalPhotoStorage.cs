using System;
using System.Collections.Generic;
using System.Text;

namespace Usterki.Infrastructure.Storage;

public sealed class LocalPhotoStorage : IPhotoStorage
{
    public const int MaxStoredFileSizeBytes = 10 * 1024 * 1024;

    private readonly string _rootPath;

    public IEnumerable<StoredPhotoFile> EnumerateFilesOlderThan(
    DateTime cutoffUtc)
    {
        if (cutoffUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "Czas graniczny musi być podany w UTC.",
                nameof(cutoffUtc));
        }

        var enumerationOptions = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = false,
            ReturnSpecialDirectories = false,
            AttributesToSkip =
                FileAttributes.ReparsePoint |
                FileAttributes.Directory
        };

        foreach (var path in Directory.EnumerateFiles(
            _rootPath,
            "*",
            enumerationOptions))
        {
            var extension = Path.GetExtension(path);

            if (extension is not (".bin" or ".tmp"))
            {
                continue;
            }

            var name = Path.GetFileNameWithoutExtension(path);

            if (!Guid.TryParseExact(name, "N", out var storageId) ||
                storageId == Guid.Empty)
            {
                continue;
            }

            
            var expectedName = $"{storageId:N}{extension}";

            if (!string.Equals(
                Path.GetFileName(path),
                expectedName,
                StringComparison.Ordinal))
            {
                continue;
            }

            var info = new FileInfo(path);
            info.Refresh();

            if (!info.Exists ||
                (info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            if (info.LastWriteTimeUtc > cutoffUtc)
            {
                continue;
            }

            yield return new StoredPhotoFile(
                storageId,
                extension == ".tmp",
                info.LastWriteTimeUtc,
                info.Length);
        }
    }

    public PhotoFileRemovalResult RemoveIfUnchanged(
        StoredPhotoFile file,
        DateTime cutoffUtc,
        bool dryRun)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (cutoffUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "Czas graniczny musi być podany w UTC.",
                nameof(cutoffUtc));
        }

        
        var path = Path.ChangeExtension(
            GetFilePath(file.StorageId),
            file.IsTemporary ? ".tmp" : ".bin");

        var info = new FileInfo(path);
        info.Refresh();

        if (!info.Exists ||
            (info.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            return PhotoFileRemovalResult.Skipped;
        }

        
        if (info.LastWriteTimeUtc > cutoffUtc ||
            info.LastWriteTimeUtc != file.LastWriteTimeUtc ||
            info.Length != file.Length)
        {
            return PhotoFileRemovalResult.Skipped;
        }

        if (dryRun)
        {
            return PhotoFileRemovalResult.WouldDelete;
        }

        File.Delete(path);

        return PhotoFileRemovalResult.Deleted;
    }
    public LocalPhotoStorage(string rootPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);

        if (!Path.IsPathFullyQualified(rootPath))
        {
            throw new ArgumentException(
                "Katalog zdjęć musi mieć ścieżkę bezwzględną.",
                nameof(rootPath));
        }

        _rootPath = Path.GetFullPath(rootPath);

        Directory.CreateDirectory(_rootPath);
    }

    public async Task<Guid> SaveAsync(
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken = default)
    {
        if (content.IsEmpty)
        {
            throw new ArgumentException(
                "Plik nie może być pusty.",
                nameof(content));
        }

        if (content.Length > MaxStoredFileSizeBytes)
        {
            throw new ArgumentException(
                "Plik przekracza limit 10 MiB.",
                nameof(content));
        }

        cancellationToken.ThrowIfCancellationRequested();

        var storageId = Guid.NewGuid();

        var finalPath = GetFilePath(storageId);
        var temporaryPath = Path.Combine(
            _rootPath,
            $"{storageId:N}.tmp");

        try
        {
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                options: FileOptions.Asynchronous))
            {
                await stream.WriteAsync(
                    content,
                    cancellationToken);

                await stream.FlushAsync(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();

            File.Move(
                temporaryPath,
                finalPath,
                overwrite: false);

            return storageId;
        }
        finally
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch (IOException)
            {
                //pozostały plik tymczasowy posprząta zadanie w tle
            }
            catch (UnauthorizedAccessException)
            {
                //sprzątanie zostanie ponowione przez zadanie w tle
            }
        }
    }

    public Task<Stream?> OpenReadAsync(
        Guid storageId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var path = GetFilePath(storageId);

        try
        {
            Stream stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 81920,
                options:
                    FileOptions.Asynchronous |
                    FileOptions.SequentialScan);

            return Task.FromResult<Stream?>(stream);
        }
        catch (FileNotFoundException)
        {
            return Task.FromResult<Stream?>(null);
        }
    }

    public Task DeleteAsync(
        Guid storageId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        File.Delete(GetFilePath(storageId));

        return Task.CompletedTask;
    }

    private string GetFilePath(Guid storageId)
    {
        if (storageId == Guid.Empty)
        {
            throw new ArgumentException(
                "Identyfikator pliku nie może być pusty.",
                nameof(storageId));
        }

        return Path.Combine(
            _rootPath,
            $"{storageId:N}.bin");
    }
}