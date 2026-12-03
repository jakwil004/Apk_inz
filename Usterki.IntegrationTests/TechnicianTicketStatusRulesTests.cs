using Usterki.Domain.Enums;
using Usterki.Domain.Rules;
using Xunit;

namespace Usterki.IntegrationTests;

public sealed class TechnicianTicketStatusRulesTests
{
    [Theory]
    [InlineData(
        TicketStatus.New,
        TicketStatus.InProgress,
        true)]
    [InlineData(
        TicketStatus.InProgress,
        TicketStatus.Resolved,
        true)]
    [InlineData(
        TicketStatus.New,
        TicketStatus.Resolved,
        false)]
    [InlineData(
        TicketStatus.New,
        TicketStatus.Rejected,
        false)]
    [InlineData(
        TicketStatus.InProgress,
        TicketStatus.Rejected,
        false)]
    [InlineData(
        TicketStatus.Resolved,
        TicketStatus.Closed,
        false)]
    [InlineData(
        TicketStatus.Resolved,
        TicketStatus.InProgress,
        false)]
    [InlineData(
        TicketStatus.Closed,
        TicketStatus.InProgress,
        false)]
    [InlineData(
        TicketStatus.New,
        TicketStatus.New,
        false)]
    public void CanChange_RespectsTechnicianPermissions(
        TicketStatus current,
        TicketStatus target,
        bool expected)
    {
        var result = TechnicianTicketStatusRules.CanChange(
            current,
            target);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void Resolved_HasNoFurtherTechnicianActions()
    {
        //sprawdzenie, że serwisant nie może zmienić statusu z Resolved na InProgress
        Assert.True(TicketStatusRules.CanChange(
            TicketStatus.Resolved,
            TicketStatus.InProgress));

        
        var targets =
            TechnicianTicketStatusRules.GetAllowedTargets(
                TicketStatus.Resolved);

        Assert.Empty(targets);
    }
}