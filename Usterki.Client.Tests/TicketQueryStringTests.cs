using System.ComponentModel.DataAnnotations;
using Usterki.Client.Tickets;
using Usterki.Contracts.Tickets;
using Xunit;

namespace Usterki.Client.Tests;

public sealed class TicketQueryStringTests
{
    [Fact]
    public void Search_CannotIntroduceAdditionalQueryParameters()
    {
        const string search = "wyciek &Status=Closed + łazienka?";

        var path = TicketQueryString.BuildMinePath(
            new TicketListQuery
            {
                Search = search,
                Status = "New"
            });

        var parameters = ParseQuery(path);

        Assert.Equal(search, parameters["Search"]);
        Assert.Equal("New", parameters["Status"]);

        Assert.Equal(5, parameters.Count);
        Assert.StartsWith("api/tickets/mine?", path);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public void InvalidPagination_IsRejected(int page, int pageSize)
    {
        var query = new TicketListQuery
        {
            Page = page,
            PageSize = pageSize
        };

        Assert.Throws<ValidationException>(
            () => TicketQueryString.BuildMinePath(query));
    }

    [Fact]
    public void ConflictingAssignmentFilters_AreRejected()
    {
        var query = new TicketListQuery
        {
            AssignedTechnicianId = Guid.NewGuid(),
            UnassignedOnly = true
        };

        Assert.Throws<ValidationException>(
            () => TicketQueryString.BuildMinePath(query));
    }

    [Fact]
    public void DateFilter_IsConvertedToUtc()
    {
        var query = new TicketListQuery
        {
            CreatedFromUtc = new DateTimeOffset(
                2026, 11, 30, 10, 0, 0,
                TimeSpan.FromHours(2))
        };

        var parameters = ParseQuery(
            TicketQueryString.BuildMinePath(query));

        Assert.Equal(
            "2026-11-30T08:00:00.0000000+00:00",
            parameters["CreatedFromUtc"]);
    }

    private static Dictionary<string, string> ParseQuery(string path)
    {
        var query = path[(path.IndexOf('?') + 1)..];

        return query
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .ToDictionary(
                pair => Uri.UnescapeDataString(pair[0]),
                pair => Uri.UnescapeDataString(pair[1]));
    }
}