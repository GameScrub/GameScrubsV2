using FluentAssertions;
using GameScrubsV2.Enums;
using GameScrubsV2.IntegrationTests.Infrastructure;
using GameScrubsV2.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static GameScrubsV2.Common.Json.SerializerOptions;

namespace GameScrubsV2.IntegrationTests.Tests.Bracket;

/// <summary>
/// Markers pair each winners bracket match with the losers bracket match its loser drops into,
/// so the bracket view can show where a dropped player came from. Routing changes move drops
/// between losers matches, and the markers have to move with them.
/// </summary>
public class BracketPositionMarkerTests : IntegrationTestBase
{
    public BracketPositionMarkerTests(DatabaseFixture databaseFixture) : base(databaseFixture) { }

    [Theory]
    [InlineData(BracketType.Double_8)]
    [InlineData(BracketType.Double_16)]
    [InlineData(BracketType.Double_32)]
    public async Task LosersMatch_ReceivingADrop_HasTheMarkerOfTheWinnersMatchThatFeedsIt(BracketType type)
    {
        // Arrange
        var positions = await GetPositions(type);
        var drops = positions.Where(position => !string.IsNullOrEmpty(position.LoseLocation)).ToList();

        // Act
        var mismatches = new List<string>();

        foreach (var winnersMatch in drops)
        {
            var losersMatch = positions.SingleOrDefault(position => position.Player1 == winnersMatch.LoseLocation
                                                                    || position.Player2 == winnersMatch.LoseLocation);

            if (losersMatch is null)
            {
                mismatches.Add($"{winnersMatch.Player1} v {winnersMatch.Player2} drops into {winnersMatch.LoseLocation}, which no match uses");
                continue;
            }

            if (winnersMatch.MarkerPosition is null || losersMatch.MarkerPosition != winnersMatch.MarkerPosition)
            {
                mismatches.Add($"{winnersMatch.Player1} v {winnersMatch.Player2} (marker {Show(winnersMatch.MarkerPosition)}) "
                               + $"drops into {losersMatch.Player1} v {losersMatch.Player2} (marker {Show(losersMatch.MarkerPosition)})");
            }
        }

        // Assert
        drops.Should().NotBeEmpty();
        mismatches.Should().BeEmpty();
    }

    private static string Show(int? marker) => marker?.ToString() ?? "none";

    private async Task<List<BracketPosition>> GetPositions(BracketType type)
    {
        using var scope = Factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<GameScrubsV2DbContext>();

        return await dbContext.BracketPositions
            .AsNoTracking()
            .Where(position => position.Type == type)
            .ToListAsync();
    }
}
