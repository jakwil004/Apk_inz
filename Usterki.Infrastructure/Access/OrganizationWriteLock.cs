using System;
using System.Collections.Generic;
using System.Text;
using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Usterki.Infrastructure.Persistence;

namespace Usterki.Infrastructure.Access;

public static class OrganizationWriteLock
{
    public static async Task<IDbContextTransaction> BeginAsync(
        AppDbContext db,
        Guid organizationId,
        CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException(
                "Ta operacja ma już otwartą transakcję.");
        }

        var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        try
        {
            await db.Organizations
                .FromSqlInterpolated(
                    $"""
                    SELECT *
                    FROM "Organizations"
                    WHERE "Id" = {organizationId}
                    FOR NO KEY UPDATE
                    """)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }
}