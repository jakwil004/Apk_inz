using System;
using System.Collections.Generic;
using System.Text;
using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Usterki.Infrastructure.Persistence;

namespace Usterki.Infrastructure.Storage;

public sealed class PhotoCleanupService
{
    private readonly AppDbContext _db;
    private readonly LocalPhotoStorage _storage;
    private readonly PhotoCleanupOptions _options;
    private readonly ILogger<PhotoCleanupService> _logger;

    public PhotoCleanupService(
        AppDbContext db,
        LocalPhotoStorage storage,
        IOptions<PhotoCleanupOptions> options,
        ILogger<PhotoCleanupService> logger)
    {
        _db = db;
        _storage = storage;
        _options = options.Value;
        _logger = logger;

        Validator.ValidateObject(
            _options,
            new ValidationContext(_options),
            validateAllProperties: true);
    }

    public async Task<PhotoCleanupResult> RunOnceAsync(
        CancellationToken cancellationToken = default)
    {
        var result = new PhotoCleanupResult();

        var cutoffUtc = DateTime.UtcNow.AddHours(
            -_options.MinimumAgeHours);

        var candidates = _storage.EnumerateFilesOlderThan(cutoffUtc);

        //sprawdzanie wszystkich partii, bo nie wiemy czy w międzyczasie nie powstały nowe zgłoszenia
        foreach (var batch in candidates.Chunk(_options.BatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using var transaction =
                await PhotoStorageGate.TryBeginCleanupAsync(
                    _db,
                    cancellationToken);

            if (transaction is null)
            {
                result.Busy = true;
                return result;
            }

            var storageIds = batch
                .Select(file => file.StorageId)
                .Distinct()
                .ToArray();

            //Sprawdzamy wszystkie organizacje jak zawiedzie nie usuwamy niczego

            var referencedIds = await _db.TicketPhotos
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(photo => storageIds.Contains(photo.StorageId))
                .Select(photo => photo.StorageId)
                .Distinct()
                .ToListAsync(cancellationToken);

            var referenced = referencedIds.ToHashSet();

            
            foreach (var file in batch)
            {
                cancellationToken.ThrowIfCancellationRequested();

                result.Scanned++;

                if (referenced.Contains(file.StorageId))
                {
                    result.Referenced++;
                    continue;
                }

                try
                {
                    var removal = _storage.RemoveIfUnchanged(
                        file,
                        cutoffUtc,
                        _options.DryRun);

                    if (removal is
                        PhotoFileRemovalResult.WouldDelete or
                        PhotoFileRemovalResult.Deleted)
                    {
                        result.Eligible++;
                    }

                    if (removal == PhotoFileRemovalResult.Deleted)
                    {
                        result.Deleted++;
                    }
                }
                catch (Exception exception)
                    when (exception is
                        IOException or UnauthorizedAccessException)
                {
                    result.Failed++;

                    _logger.LogWarning(
                        exception,
                        "Nie udało się usunąć osieroconego pliku. " +
                        "StorageId: {StorageId}, Temporary: {Temporary}",
                        file.StorageId,
                        file.IsTemporary);
                }
            }

            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }
}