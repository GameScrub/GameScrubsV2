using System.Net;
using System.Text.Json;
using FluentAssertions;
using GameScrubsV2.Enums;
using GameScrubsV2.IntegrationTests.Infrastructure;
using GameScrubsV2.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static GameScrubsV2.Common.Json.SerializerOptions;

namespace GameScrubsV2.IntegrationTests.Tests.Placement;

/// <summary>
/// Routing changes arrive through migrations, which can run while the app is up. The bracket view
/// and scoring must keep using the same routing until the cache refreshes, or a dropped player is
/// moved to one losers slot while the bracket view draws them in another.
/// </summary>
public class BracketPositionsCacheTests : IntegrationTestBase
{
    private const BracketType Type = BracketType.Double_8;

    // Winners round 2 top match in the 8 player bracket, and where its loser drops
    private const string Player1 = "w9";
    private const string Player2 = "w10";
    private const string CurrentDrop = "l8";
    private const string ChangedDrop = "l6";

    public BracketPositionsCacheTests(DatabaseFixture databaseFixture) : base(databaseFixture) { }

    [Fact]
    public async Task Scoring_AfterRoutingChangesInTheDatabase_FollowsTheRoutingTheBracketViewShows()
    {
        // Arrange
        var bracket = await TestDataHelper.CreateBracket(Factory, type: Type);
        await TestDataHelper.AddPlayers(Factory, bracket.Id, 8);
        var startResponse = await HttpClient.PostAsync("/api/brackets/change-status",
            CreateJsonContent(new { BracketId = bracket.Id, Status = BracketStatus.Started }));
        startResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var viewDrop = (await GetViewPositions()).Single(position => position.Player1 == Player1).LoseLocation;
        viewDrop.Should().Be(CurrentDrop);

        try
        {
            // A routing migration runs while the app is up
            await SetDrop(CurrentDrop, ChangedDrop);

            // Act - play the two first round matches feeding w9 and w10, then w9 v w10
            await SetWinner(bracket.Id, "w1");
            await SetWinner(bracket.Id, "w3");
            var loser = (await GetPlacements(bracket.Id)).Single(placement => placement.BracketPlace == Player2);
            await SetWinner(bracket.Id, Player1);

            // Assert
            var placements = await GetPlacements(bracket.Id);
            placements.Should().ContainSingle(placement => placement.BracketPlace == viewDrop)
                .Which.PlayerName.Should().Be(loser.PlayerName);
            placements.Should().NotContain(placement => placement.BracketPlace == ChangedDrop);
        }
        finally
        {
            await SetDrop(ChangedDrop, CurrentDrop);
        }
    }

    private async Task SetWinner(int bracketId, string bracketPlace)
    {
        var winner = (await GetPlacements(bracketId)).Single(placement => placement.BracketPlace == bracketPlace);
        var response = await HttpClient.PostAsync($"/api/brackets/{bracketId}/placements/score/{winner.Id}", null);
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    private async Task<List<PositionResponse>> GetViewPositions()
    {
        var response = await HttpClient.GetAsync($"/api/brackets/positions/{Type}");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var content = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<List<PositionResponse>>(content, DefaultJsonSerializerOptions)!;
    }

    private async Task SetDrop(string from, string to)
    {
        using var scope = Factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<GameScrubsV2DbContext>();

        var position = await dbContext.BracketPositions.SingleAsync(position => position.Type == Type
                                                                               && position.Player1 == Player1
                                                                               && position.Player2 == Player2
                                                                               && position.LoseLocation == from);
        position.LoseLocation = to;
        await dbContext.SaveChangesAsync();
    }

    private async Task<List<Models.Placement>> GetPlacements(int bracketId)
    {
        using var scope = Factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<GameScrubsV2DbContext>();

        return await dbContext.Placements
            .AsNoTracking()
            .Where(placement => placement.BracketId == bracketId)
            .ToListAsync();
    }

    private record PositionResponse(string? Player1, string? Player2, string? LoseLocation);
}
