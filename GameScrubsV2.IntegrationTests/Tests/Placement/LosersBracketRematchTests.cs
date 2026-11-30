using System.Net;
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
/// Plays double elimination brackets through the API and checks the losers bracket crossover:
/// a player who drops from the winners bracket must not face someone they already played
/// in their first losers bracket match.
///
/// Later losers rounds can produce a rematch in any double elimination bracket (two players
/// can both win their way to the same losers match), so only the drop-in match is checked.
/// The losers final is excluded: the winners final loser can meet anyone there.
/// </summary>
public class LosersBracketRematchTests : IntegrationTestBase
{
    private const string ResetPlayer1 = "r1";

    public LosersBracketRematchTests(DatabaseFixture databaseFixture) : base(databaseFixture) { }

    private const int TopPlayerWins = -1;
    private const int BottomPlayerWins = -2;
    private const int RandomRuns = 50;

    /// <summary>
    /// Each bracket size is played with the top player always winning, the bottom player
    /// always winning, and a number of seeded random runs (outcome is the random seed).
    /// </summary>
    public static TheoryData<BracketType, int> Brackets()
    {
        var data = new TheoryData<BracketType, int>();

        foreach (var type in new[] { BracketType.Double_8, BracketType.Double_16, BracketType.Double_32 })
        {
            data.Add(type, TopPlayerWins);
            data.Add(type, BottomPlayerWins);

            for (var seed = 1; seed <= RandomRuns; seed++)
            {
                data.Add(type, seed);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Brackets))]
    public async Task DroppedPlayer_FirstLosersMatch_IsNotARematch(BracketType type, int outcome)
    {
        // Arrange
        var size = int.Parse(type.ToString().Split('_').Last());
        var bracket = await TestDataHelper.CreateBracket(Factory, type: type);
        await TestDataHelper.AddPlayers(Factory, bracket.Id, size);

        var startResponse = await HttpClient.PostAsync("/api/brackets/change-status",
            CreateJsonContent(new { BracketId = bracket.Id, Status = BracketStatus.Started }));
        startResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var positions = await GetPositions(type);
        var grandFinals = GetGrandFinals(positions);
        var losersFinal = positions.Single(position => string.IsNullOrEmpty(position.LoseLocation)
                                                       && (position.WinLocation == grandFinals.Player1
                                                           || position.WinLocation == grandFinals.Player2));

        var random = new Random(outcome);
        var opponents = new Dictionary<string, HashSet<string>>();
        var dropSlots = new Dictionary<string, string>();
        var rematches = new List<string>();

        // Act - play every match up to the grand finals
        while (true)
        {
            var placements = await GetPlacements(bracket.Id);
            var playerAt = placements.ToDictionary(placement => placement.BracketPlace!);

            var match = positions
                .Where(position => position != grandFinals && position.Player1 != ResetPlayer1)
                .FirstOrDefault(position => playerAt.ContainsKey(position.Player1!)
                                            && playerAt.ContainsKey(position.Player2!)
                                            && !playerAt.ContainsKey(position.WinLocation!));

            if (match is null)
            {
                break;
            }

            var top = playerAt[match.Player1!];
            var bottom = playerAt[match.Player2!];
            var topName = top.PlayerName!;
            var bottomName = bottom.PlayerName!;

            if (match != losersFinal)
            {
                foreach (var (player, slot, opponent) in new[] { (topName, match.Player1!, bottomName), (bottomName, match.Player2!, topName) })
                {
                    var isFirstLosersMatch = dropSlots.TryGetValue(player, out var dropSlot) && dropSlot == slot;

                    if (isFirstLosersMatch && opponents.GetValueOrDefault(player)?.Contains(opponent) == true)
                    {
                        rematches.Add($"{player} dropped into {slot} and met {opponent} again");
                    }
                }
            }

            var topWins = outcome switch
            {
                TopPlayerWins => true,
                BottomPlayerWins => false,
                _ => random.Next(2) == 0
            };

            var (winner, loser) = topWins ? (top, bottom) : (bottom, top);

            var response = await HttpClient.PostAsync($"/api/brackets/{bracket.Id}/placements/score/{winner.Id}", null);
            response.StatusCode.Should().Be(HttpStatusCode.NoContent);

            opponents.TryAdd(topName, []);
            opponents.TryAdd(bottomName, []);
            opponents[topName].Add(bottomName);
            opponents[bottomName].Add(topName);

            if (!string.IsNullOrEmpty(match.LoseLocation))
            {
                dropSlots[loser.PlayerName!] = match.LoseLocation;
            }
        }

        // Assert
        var finalPlacements = await GetPlacements(bracket.Id);
        finalPlacements.Should().Contain(placement => placement.BracketPlace == grandFinals.Player1,
            "the bracket should be played through to the grand finals");
        finalPlacements.Should().Contain(placement => placement.BracketPlace == grandFinals.Player2,
            "the bracket should be played through to the grand finals");

        dropSlots.Should().HaveCount(size - 1, "every player but the winners bracket champion drops once");
        rematches.Should().BeEmpty();
    }

    /// <summary>
    /// The grand finals is the match that wins into the champion slot: a WinLocation that is
    /// not a player slot of any match. The grand final reset (r1, r2) wins into the same slot.
    /// </summary>
    private static BracketPosition GetGrandFinals(List<BracketPosition> positions)
    {
        var playerSlots = positions
            .SelectMany(position => new[] { position.Player1, position.Player2 })
            .ToHashSet();

        return positions.Single(position => !playerSlots.Contains(position.WinLocation)
                                            && position.Player1 != ResetPlayer1);
    }

    private async Task<List<BracketPosition>> GetPositions(BracketType type)
    {
        using var scope = Factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<GameScrubsV2DbContext>();

        return await dbContext.BracketPositions
            .AsNoTracking()
            .Where(position => position.Type == type)
            .OrderBy(position => position.Id)
            .ToListAsync();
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
}
