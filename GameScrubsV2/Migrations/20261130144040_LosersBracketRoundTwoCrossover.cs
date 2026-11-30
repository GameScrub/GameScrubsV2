using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameScrubsV2.Migrations
{
    /// <summary>
    /// Fixes the winners round 2 drops for 16 and 32 player double elimination.
    ///
    /// LosersBracketCrossover reversed the round 2 drops (top of the winners bracket to the bottom
    /// of the losers bracket). That mixes both halves of the bracket in each later losers match, so
    /// the round 3 (16) or round 4 (32) drop could still face someone they had already played
    /// in their first losers match.
    ///
    /// Swapping adjacent pairs instead keeps each half of the winners bracket in its own half of the
    /// losers bracket until the later drops cross over. A search over every drop assignment found this
    /// is the only one (keeping the existing round 3 and round 4 swaps) with no drop-in rematch.
    /// The 8 player bracket is unchanged: reversing two drops is the same as swapping one pair.
    ///
    /// The losers matches that receive the drops get their MarkerPosition updated so the
    /// markers still point at the winners match that feeds them.
    /// </summary>
    public partial class LosersBracketRoundTwoCrossover : Migration
    {
        // (Type, Player1, Player2, Old LoseLocation, New LoseLocation) for winners round 2 matches
        private static readonly (int Type, string Player1, string Player2, string Old, string New)[] LoseLocationChanges =
        [
            // Double Elimination 16-player (Type 4)
            (4, "w17", "w18", "l16", "l12"),
            (4, "w19", "w20", "l14", "l10"),
            (4, "w21", "w22", "l12", "l16"),
            (4, "w23", "w24", "l10", "l14"),

            // Double Elimination 32-player (Type 5)
            (5, "w33", "w34", "l32", "l26"),
            (5, "w35", "w36", "l31", "l25"),
            (5, "w37", "w38", "l30", "l28"),
            (5, "w39", "w40", "l29", "l27"),
            (5, "w41", "w42", "l28", "l30"),
            (5, "w43", "w44", "l27", "l29"),
            (5, "w45", "w46", "l26", "l32"),
            (5, "w47", "w48", "l25", "l31"),
        ];

        // (Type, Player1, Player2, Old MarkerPosition, New MarkerPosition) for losers round 2 matches
        private static readonly (int Type, string Player1, string Player2, int Old, int New)[] MarkerChanges =
        [
            // Double Elimination 16-player (Type 4)
            (4, "l9", "l10", 8, 6),
            (4, "l11", "l12", 7, 5),
            (4, "l13", "l14", 6, 8),
            (4, "l15", "l16", 5, 7),

            // Double Elimination 32-player (Type 5)
            (5, "l17", "l25", 16, 10),
            (5, "l18", "l26", 15, 9),
            (5, "l19", "l27", 14, 12),
            (5, "l20", "l28", 13, 11),
            (5, "l21", "l29", 12, 14),
            (5, "l22", "l30", 11, 13),
            (5, "l23", "l31", 10, 16),
            (5, "l24", "l32", 9, 15),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) => Apply(migrationBuilder, reverse: false);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) => Apply(migrationBuilder, reverse: true);

        private static void Apply(MigrationBuilder migrationBuilder, bool reverse)
        {
            foreach (var (type, player1, player2, oldLocation, newLocation) in LoseLocationChanges)
            {
                var (from, to) = reverse ? (newLocation, oldLocation) : (oldLocation, newLocation);

                migrationBuilder.Sql($@"
                    UPDATE [dbo].[BracketPositions] SET [LoseLocation] = '{to}'
                    WHERE [Type] = {type} AND [Player1] = '{player1}' AND [Player2] = '{player2}' AND [LoseLocation] = '{from}';");
            }

            foreach (var (type, player1, player2, oldMarker, newMarker) in MarkerChanges)
            {
                var (from, to) = reverse ? (newMarker, oldMarker) : (oldMarker, newMarker);

                migrationBuilder.Sql($@"
                    UPDATE [dbo].[BracketPositions] SET [MarkerPosition] = {to}
                    WHERE [Type] = {type} AND [Player1] = '{player1}' AND [Player2] = '{player2}' AND [MarkerPosition] = {from};");
            }
        }
    }
}
