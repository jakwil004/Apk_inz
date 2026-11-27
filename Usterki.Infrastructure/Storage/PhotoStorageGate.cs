using System;
using System.Collections.Generic;
using System.Text;

using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Usterki.Infrastructure.Persistence;

namespace Usterki.Infrastructure.Storage;

public static class PhotoStorageGate
{
    //grupa blokad dla wszystkich operacji magazynu zdjęć
    private const int LockGroup = 0x555354;
    private const int PhotoResource = 1;

    public static async Task<IDbContextTransaction> BeginUploadAsync(
        AppDbContext db,
        CancellationToken cancellationToken = default)
    {
        var transaction = await BeginTransactionAsync(
            db,
            cancellationToken);

        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                SELECT pg_advisory_xact_lock_shared(
                    {LockGroup},
                    {PhotoResource})
                """,
                cancellationToken);

            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public static async Task<IDbContextTransaction?> TryBeginCleanupAsync(
        AppDbContext db,
        CancellationToken cancellationToken = default)
    {
        var transaction = await BeginTransactionAsync(
            db,
            cancellationToken);

        try
        {
            var acquired = await db.Database
                .SqlQuery<bool>(
                    $"""
                    SELECT pg_try_advisory_xact_lock(
                        {LockGroup},
                        {PhotoResource}) AS "Value"
                    """)
                .SingleAsync(cancellationToken);

            if (!acquired)
            {
                await transaction.DisposeAsync();
                return null;
            }

            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    private static Task<IDbContextTransaction> BeginTransactionAsync(
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException(
                "Operacja magazynu zdjęć ma już otwartą transakcję.");
        }

        return db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);
    }
}