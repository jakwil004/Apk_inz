using System;
using System.Collections.Generic;
using System.Text;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Usterki.Domain.Entities;
using Usterki.Infrastructure.Persistence;
using Usterki.Infrastructure.Storage;
using Xunit;

namespace Usterki.IntegrationTests;

public partial class SecurityIntegrationTests
{
    [Fact]
    public async Task Cleanup_DeletesOnlyOldUnreferencedFiles()
    {
        var first = await CreateTicketScenarioAsync();
        var second = await CreateTicketScenarioAsync();

        var firstTicket = await CreateTicketForAsync(
            first.Resident,
            first.Unit.Id);

        var secondTicket = await CreateTicketForAsync(
            second.Resident,
            second.Unit.Id);

        using var files = new CleanupTestDirectory();

        var firstReferenced = await files.AddAsync(
            temporary: false,
            old: true);

        var secondReferenced = await files.AddAsync(
            temporary: false,
            old: true);

        var orphan = await files.AddAsync(
            temporary: false,
            old: true);

        var temporary = await files.AddAsync(
            temporary: true,
            old: true);

        var fresh = await files.AddAsync(
            temporary: false,
            old: false);

        var unknownFile = Path.Combine(
            files.RootPath,
            "unknown.bin");

        await File.WriteAllTextAsync(unknownFile, "Nie usuwać.");
        File.SetLastWriteTimeUtc(
            unknownFile,
            DateTime.UtcNow.AddDays(-3));

        var subdirectory = Path.Combine(files.RootPath, "archive");
        Directory.CreateDirectory(subdirectory);

        var nestedFile = Path.Combine(
            subdirectory,
            $"{Guid.NewGuid():N}.bin");

        await File.WriteAllBytesAsync(
            nestedFile,
            new byte[] { 1, 2, 3 });

        File.SetLastWriteTimeUtc(
            nestedFile,
            DateTime.UtcNow.AddDays(-3));

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        db.TicketPhotos.AddRange(
            CreateCleanupTestPhoto(
                firstTicket.Id,
                first.Resident.UserId,
                firstReferenced),
            CreateCleanupTestPhoto(
                secondTicket.Id,
                second.Resident.UserId,
                secondReferenced));

        await db.SaveChangesAsync();

        var cleaner = CreatePhotoCleaner(
            db,
            files.Storage,
            dryRun: false);

        var result = await cleaner.RunOnceAsync();

        Assert.False(result.Busy);
        Assert.Equal(4, result.Scanned);
        Assert.Equal(2, result.Referenced);
        Assert.Equal(2, result.Deleted);
        Assert.Equal(0, result.Failed);

        
        Assert.True(File.Exists(files.PathFor(firstReferenced)));
        Assert.True(File.Exists(files.PathFor(secondReferenced)));

        Assert.False(File.Exists(files.PathFor(orphan)));
        Assert.False(File.Exists(
            files.PathFor(temporary, temporary: true)));

        Assert.True(File.Exists(files.PathFor(fresh)));
        Assert.True(File.Exists(unknownFile));
        Assert.True(File.Exists(nestedFile));
    }

    [Fact]
    public async Task Cleanup_DryRunAndRepeatedExecution_AreSafe()
    {
        using var files = new CleanupTestDirectory();

        var orphan = await files.AddAsync(
            temporary: false,
            old: true);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var dryRun = CreatePhotoCleaner(
            db,
            files.Storage,
            dryRun: true);

        var preview = await dryRun.RunOnceAsync();

        Assert.Equal(1, preview.Eligible);
        Assert.Equal(0, preview.Deleted);
        Assert.True(File.Exists(files.PathFor(orphan)));

        var cleaner = CreatePhotoCleaner(
            db,
            files.Storage,
            dryRun: false);

        var firstRun = await cleaner.RunOnceAsync();

        Assert.Equal(1, firstRun.Deleted);
        Assert.False(File.Exists(files.PathFor(orphan)));

        var secondRun = await cleaner.RunOnceAsync();

        Assert.Equal(0, secondRun.Deleted);
        Assert.Equal(0, secondRun.Failed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cleanup_RespectsUncommittedUpload(
        bool commitUpload)
    {
        var scenario = await CreateTicketScenarioAsync();

        var ticket = await CreateTicketForAsync(
            scenario.Resident,
            scenario.Unit.Id);

        using var files = new CleanupTestDirectory();

        await using var uploadScope =
            _factory.Services.CreateAsyncScope();

        await using var cleanupScope =
            _factory.Services.CreateAsyncScope();

        var uploadDb = uploadScope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var cleanupDb = cleanupScope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        await using var uploadTransaction =
            await PhotoStorageGate.BeginUploadAsync(uploadDb);

        var storageId = await files.Storage.SaveAsync(
            new byte[] { 1, 2, 3 });

        //długi zapis
        File.SetLastWriteTimeUtc(
            files.PathFor(storageId),
            DateTime.UtcNow.AddDays(-3));

        uploadDb.TicketPhotos.Add(CreateCleanupTestPhoto(
            ticket.Id,
            scenario.Resident.UserId,
            storageId));


        await uploadDb.SaveChangesAsync();

        var cleaner = CreatePhotoCleaner(
            cleanupDb,
            files.Storage,
            dryRun: false);

        var blocked = await cleaner.RunOnceAsync();

        Assert.True(blocked.Busy);
        Assert.Equal(0, blocked.Deleted);
        Assert.True(File.Exists(files.PathFor(storageId)));

        if (commitUpload)
        {
            await uploadTransaction.CommitAsync();
        }
        else
        {
            await uploadTransaction.RollbackAsync();
        }

        var completed = await cleaner.RunOnceAsync();

        Assert.False(completed.Busy);

        if (commitUpload)
        {
            Assert.Equal(1, completed.Referenced);
            Assert.Equal(0, completed.Deleted);
            Assert.True(File.Exists(files.PathFor(storageId)));
        }
        else
        {
            Assert.Equal(1, completed.Deleted);
            Assert.False(File.Exists(files.PathFor(storageId)));
        }
    }

    [Fact]
    public async Task Cleanup_DatabaseReadFailure_DoesNotDeleteFiles()
    {
        using var files = new CleanupTestDirectory();

        var orphan = await files.AddAsync(
            temporary: false,
            old: true);

        await using var scope = _factory.Services.CreateAsyncScope();

        var originalDb = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var failingOptions =
            new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(originalDb.Database.GetConnectionString())
                .AddInterceptors(new FailPhotoLookupInterceptor())
                .Options;

        await using var failingDb =
            ActivatorUtilities.CreateInstance<AppDbContext>(
                scope.ServiceProvider,
                failingOptions);

        var cleaner = CreatePhotoCleaner(
            failingDb,
            files.Storage,
            dryRun: false);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => cleaner.RunOnceAsync());

        Assert.Equal(
            "Simulated photo lookup failure.",
            exception.Message);

        Assert.True(File.Exists(files.PathFor(orphan)));
    }

    [Fact]
    public async Task Cleanup_ChangedFile_IsNotDeletedUsingOldMetadata()
    {
        using var files = new CleanupTestDirectory();

        var storageId = await files.AddAsync(
            temporary: false,
            old: true);

        var cutoff = DateTime.UtcNow.AddHours(-24);

        var candidate = Assert.Single(
            files.Storage.EnumerateFilesOlderThan(cutoff));


        await File.WriteAllBytesAsync(
            files.PathFor(storageId),
            new byte[] { 1, 2, 3, 4 });

        File.SetLastWriteTimeUtc(
            files.PathFor(storageId),
            candidate.LastWriteTimeUtc);

        var result = files.Storage.RemoveIfUnchanged(
            candidate,
            cutoff,
            dryRun: false);

        Assert.Equal(PhotoFileRemovalResult.Skipped, result);
        Assert.True(File.Exists(files.PathFor(storageId)));
    }

    private static PhotoCleanupService CreatePhotoCleaner(
        AppDbContext db,
        LocalPhotoStorage storage,
        bool dryRun)
    {
        return new PhotoCleanupService(
            db,
            storage,
            Options.Create(new PhotoCleanupOptions
            {
                MinimumAgeHours = 24,
                BatchSize = 2,
                DryRun = dryRun
            }),
            NullLogger<PhotoCleanupService>.Instance);
    }

    private static TicketPhoto CreateCleanupTestPhoto(
        Guid ticketId,
        Guid userId,
        Guid storageId)
    {
        return new TicketPhoto
        {
            Id = Guid.NewGuid(),
            TicketId = ticketId,
            UploadedByUserId = userId,
            StorageId = storageId,
            ContentType = "image/jpeg",
            SizeBytes = 3,
            Width = 1,
            Height = 1,
            CreatedAtUtc = DateTime.UtcNow
        };
    }

    private sealed class FailPhotoLookupInterceptor : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>>
            ReaderExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<DbDataReader> result,
                CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains(
                "\"TicketPhotos\"",
                StringComparison.Ordinal))
            {
                return ValueTask.FromException<
                    InterceptionResult<DbDataReader>>(
                    new InvalidOperationException(
                        "Simulated photo lookup failure."));
            }

            return base.ReaderExecutingAsync(
                command,
                eventData,
                result,
                cancellationToken);
        }
    }

    private sealed class CleanupTestDirectory : IDisposable
    {
        public string RootPath { get; }

        public LocalPhotoStorage Storage { get; }

        public CleanupTestDirectory()
        {
            RootPath = Path.Combine(
                Path.GetTempPath(),
                "UsterkiPhotoCleanupTests",
                Guid.NewGuid().ToString("N"));

            Storage = new LocalPhotoStorage(RootPath);
        }

        public string PathFor(
            Guid storageId,
            bool temporary = false)
        {
            return Path.Combine(
                RootPath,
                $"{storageId:N}{(temporary ? ".tmp" : ".bin")}");
        }

        public async Task<Guid> AddAsync(
            bool temporary,
            bool old)
        {
            var storageId = Guid.NewGuid();
            var path = PathFor(storageId, temporary);

            await File.WriteAllBytesAsync(
                path,
                new byte[] { 1, 2, 3 });

            if (old)
            {
                File.SetLastWriteTimeUtc(
                    path,
                    DateTime.UtcNow.AddDays(-3));
            }

            return storageId;
        }

        public void Dispose()
        {
            if (Directory.Exists(RootPath))
            {
                Directory.Delete(RootPath, recursive: true);
            }
        }
    }
}