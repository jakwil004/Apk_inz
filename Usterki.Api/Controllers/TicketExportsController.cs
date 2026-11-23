using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Usterki.Api.Authorization;
using Usterki.Api.Errors;
using Usterki.Api.Exports;
using Usterki.Contracts.Tickets;
using Usterki.Domain.Entities;
using Usterki.Infrastructure.Exports;
using Usterki.Infrastructure.Persistence;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Drawing.Exceptions;


namespace Usterki.Api.Controllers;

[ApiController]
[Route("api/organizations/{organizationId:guid}/tickets/export")]
[Authorize(Policy = AuthorizationPolicies.ManageTickets)]
public sealed class TicketExportsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly TicketExportReader _reader;

    public TicketExportsController(
        AppDbContext db,
        TicketExportReader reader)
    {
        _db = db;
        _reader = reader;
    }

    [HttpGet("pdf")]
    [EnableRateLimiting("ticket-export")]
    public async Task<IActionResult> ExportPdf(
    Guid organizationId,
    [FromQuery] TicketFilterQuery filters,
    [FromServices] ILogger<TicketExportsController> logger,
    CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value,
                out var userId))
        {
            return Unauthorized();
        }

        var organizationName = await _db.Organizations
            .Where(organization => organization.Id == organizationId)
            .Select(organization => organization.Name)
            .SingleOrDefaultAsync(cancellationToken);

        if (organizationName is null)
        {
            return NotFound();
        }

        var rows = await _reader.ReadAsync(
            organizationId,
            userId,
            filters,
            cancellationToken,
            maxRows: TicketPdfWriter.MaxRows);

        if (rows.Count > TicketPdfWriter.MaxRows)
        {
            return UnprocessableEntity(ApiErrors.Create(
                HttpContext,
                StatusCodes.Status422UnprocessableEntity,
                "export_limit_exceeded",
                $"Eksport PDF może zawierać maksymalnie " +
                $"{TicketPdfWriter.MaxRows} zgłoszeń. " +
                "Zawęź filtry lub skorzystaj z CSV."));
        }

        var audit = new TicketExportAudit
        {
            OrganizationId = organizationId,
            ExportedByUserId = userId,
            Format = "PDF",
            RowCount = rows.Count,
            FiltersJson = JsonSerializer.Serialize(filters),
            GeneratedAtUtc = DateTime.UtcNow
        };

        var report = new TicketPdfReport(
            audit.Id,
            organizationName,
            audit.GeneratedAtUtc,
            DescribePdfFilters(filters),
            rows);

        cancellationToken.ThrowIfCancellationRequested();

        byte[] content;

        try
        {
            content = TicketPdfWriter.Write(report);
        }
        catch (DocumentDrawingException exception)
        {
            logger.LogWarning(
                exception,
                "Nie udało się wyrenderować raportu PDF {ReportId}.",
                audit.Id);

            return UnprocessableEntity(ApiErrors.Create(
                HttpContext,
                StatusCodes.Status422UnprocessableEntity,
                "pdf_rendering_failed",
                "Nie udało się odwzorować treści w PDF. " +
                "Może być konieczne dodanie czcionki dla użytych znaków. " +
                "Dane można wyeksportować do CSV."));
        }

        cancellationToken.ThrowIfCancellationRequested();

        _db.TicketExportAudits.Add(audit);

        await _db.SaveChangesAsync(cancellationToken);

        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";

        var fileName =
            $"usterki-{audit.GeneratedAtUtc:yyyyMMdd-HHmmss}" +
            $"-{audit.Id:N}.pdf";

        return File(
            content,
            "application/pdf",
            fileName);
    }

    [HttpGet("csv")]
    [EnableRateLimiting("ticket-export")]
    public async Task<IActionResult> ExportCsv(
        Guid organizationId,
        [FromQuery] TicketFilterQuery filters,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value,
                out var userId))
        {
            return Unauthorized();
        }

        var rows = await _reader.ReadAsync(
            organizationId,
            userId,
            filters,
            cancellationToken);

        if (rows.Count > TicketExportReader.MaxRows)
        {
            return UnprocessableEntity(ApiErrors.Create(
                HttpContext,
                StatusCodes.Status422UnprocessableEntity,
                "export_limit_exceeded",
                $"Eksport może zawierać maksymalnie " +
                $"{TicketExportReader.MaxRows} zgłoszeń. " +
                "Zawęź zakres dat lub pozostałe filtry."));
        }

        cancellationToken.ThrowIfCancellationRequested();

        var content = TicketCsvWriter.Write(rows);

        var audit = new TicketExportAudit
        {
            OrganizationId = organizationId,
            ExportedByUserId = userId,
            Format = "CSV",
            RowCount = rows.Count,
            FiltersJson = JsonSerializer.Serialize(filters),
            GeneratedAtUtc = DateTime.UtcNow
        };

        _db.TicketExportAudits.Add(audit);

        await _db.SaveChangesAsync(cancellationToken);

        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";

        var fileName =
            $"usterki-{audit.GeneratedAtUtc:yyyyMMdd-HHmmss}" +
            $"-{audit.Id:N}.csv";

        return File(
            content,
            "text/csv; charset=utf-8",
            fileName);
    }
    private static string DescribePdfFilters(TicketFilterQuery filters)
    {
        var parts = new List<string>();

        if (!string.IsNullOrEmpty(filters.Status))
        {
            parts.Add(
                $"status: {TicketPdfWriter.StatusName(filters.Status)}");
        }

        if (!string.IsNullOrEmpty(filters.Category))
        {
            parts.Add(
                $"kategoria: {TicketPdfWriter.CategoryName(filters.Category)}");
        }

        if (filters.BuildingId is Guid buildingId)
        {
            parts.Add($"budynek: {buildingId:D}");
        }

        if (filters.UnitId is Guid unitId)
        {
            parts.Add($"mieszkanie: {unitId:D}");
        }

        if (filters.AssignedTechnicianId is Guid technicianId)
        {
            parts.Add($"serwisant: {technicianId:D}");
        }

        if (filters.UnassignedOnly)
        {
            parts.Add("tylko zgłoszenia bez przydziału");
        }

        if (!string.IsNullOrWhiteSpace(filters.Search))
        {
            parts.Add($"wyszukiwanie: {filters.Search.Trim()}");
        }

        if (filters.CreatedFromUtc is DateTimeOffset from)
        {
            parts.Add(
                "utworzone od: " +
                from.UtcDateTime.ToString(
                    "yyyy-MM-dd HH:mm:ss 'UTC'",
                    CultureInfo.InvariantCulture));
        }

        if (filters.CreatedToUtc is DateTimeOffset to)
        {
            parts.Add(
                "utworzone przed: " +
                to.UtcDateTime.ToString(
                    "yyyy-MM-dd HH:mm:ss 'UTC'",
                    CultureInfo.InvariantCulture));
        }

        var sort = filters.Sort switch
        {
            "created_asc" => "od najstarszych",
            "title_asc" => "tytuł rosnąco",
            "title_desc" => "tytuł malejąco",
            _ => "od najnowszych"
        };

        var description = parts.Count == 0
            ? "brak ograniczeń"
            : string.Join("; ", parts);

        return $"{description}. Sortowanie: {sort}.";
    }
}