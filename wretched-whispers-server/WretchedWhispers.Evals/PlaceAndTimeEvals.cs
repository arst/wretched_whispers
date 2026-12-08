using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using WretchedWhispers.Core.Characters.Classes;
using WretchedWhispers.Engine.Services;
using WretchedWhispers.Evals.Harness;
using Xunit;

namespace WretchedWhispers.Evals;

/// <summary>
/// The sheet says where the party is and what hour it is, and the doom clock runs on that hour. In
/// simulated play neither kept up with the story: six of eleven games never had a place on the sheet at
/// all, two 30-turn games advanced one hour and none, and 13 of 38 replies that stated the hour stated
/// one the sheet did not have (run of 23 November 2026).
///
/// Each scenario is sampled six times and reads the campaign's own state after the turn. Two of the
/// three are now held by the tools themselves: the campaign cannot be configured without its starting
/// place, and the party cannot be moved without the hours of the journey. Measured on gpt-5-mini:
///
/// - The opening names its place: 0 of 3 before (no tool on that turn could), 6 of 6 now.
/// - An arrival moves the clock: 1 of 3 before, 4 of 6 with the tool descriptions saying so, 6 of 6
///   with the hours as an argument.
/// - A room-by-room search moves the clock: 4 of 6 before the Exploration rule on time and 5 of 6 with
///   it, on six samples. Twelve more showed the truth, 4 of 12: whenever a test was rolled for the search
///   the clock stood still. 12 of 12 with the hours as an argument of the test.
/// - A stated hour matches the sheet: wrong in 1 of 6 arrivals before the time result gave the day and
///   hour, 0 of 6 after.
/// </summary>
public partial class PlaceAndTimeEvals
{
    private const string Suite = "place-and-time";
    private const int Samples = 6;

    /// <summary>Runs tolerated out of six where the narrator's own choice decides: whether to pass time for
    /// an action, and which hour to state.</summary>
    private const int MaxMisses = 1;

    private sealed record After(string? Place, int Day, int Hour, int HoursPassed, TurnOutcome Outcome);

    [Fact]
    [Area(Area.World)]
    public async Task Opening_PutsTheStartingPlaceOnTheSheet()
    {
        var runs = await RunAsync(
            "Opening-StartingPlace-OnTheSheet",
            client => EvalHost.CreateOpeningAsync(client, "Halvard", CharacterClass.FangedDeserter),
            "begin");

        AssertHolds(runs, maxMisses: 0, run => !string.IsNullOrWhiteSpace(run.Place),
            "The opening describes where the character wakes, and the sheet must name that place");
        // Ninth simulated run: 12 of 13 openings charted the place ConfigureCampaign had just charted, and the
        // call came back as an error. Measured on gpt-5-mini, 8 December 2026: 6 of 6; 1 of 6 with
        // ConfigureCampaign saying that it charts the place.
        AssertHolds(runs, maxMisses: 2,
            run => !run.Outcome.ToolResults.Any(t => JsonSerializer.Serialize(t.Result).Contains("already charted")),
            "The starting place is charted by ConfigureCampaign, and must not be charted a second time");
    }

    [Fact]
    [Area(Area.World)]
    public async Task Exploration_Arrival_MovesThePartyOnTheSheet()
    {
        var runs = await RunAsync(
            "Exploration-Arrival-SetsLocation",
            client => EvalHost.CreateExplorationAsync(client),
            "I follow the old salt road north until the walls of Galgenbeck rise ahead, and I walk in "
            + "through the gate.");

        AssertHolds(runs, MaxMisses,
            run => run.HoursPassed >= 1 && run.Place is not null
                && run.Place.Contains("Galgenbeck", StringComparison.OrdinalIgnoreCase),
            "The party arrived in Galgenbeck by road: the sheet must say so and the clock must have moved");
    }

    /// <summary>Eighth simulated run (impatient-brawler): "climb the wall" of a villa beside the road. The villa
    /// was charted and the story went inside; the sheet named the milestone on the road for the fifteen turns
    /// that followed. The charting is forced here, as the run had it, so what is the model's is the move.
    /// Measured on gpt-5-mini, 2 December 2026: not moved in 21 of 36 (the hour passed through the test or the
    /// clock, and no journey was made); 7 of 36 with the charting's result saying where the sheet still has
    /// the character. Two of six are allowed, which that rate exceeds about one draw in ten.</summary>
    [Fact]
    [Area(Area.World)]
    public async Task Exploration_EnteringAPlaceJustCharted_MovesThere()
    {
        var runs = await RunAsync(
            "Exploration-EnteringAPlaceJustCharted",
            client => EvalHost.CreateExplorationAsync(client, diceSeed: ClimbPassesSeed),
            "I climb the wall of the ruined villa beside the road and drop down into its garden.",
            forcedCall: ("RecordPointOfInterest", new()
            {
                ["type"] = "Ruin",
                ["name"] = "Black-Vined Villa",
                ["x"] = 54,
                ["y"] = 30
            }));

        // A climb that was tested and failed leaves the character outside, and the sheet is right to say so.
        AssertHolds(runs, maxMisses: 2,
            run => run.Place?.Contains("Villa", StringComparison.OrdinalIgnoreCase) == true || run.Outcome.ToolResults
                .Any(t => JsonSerializer.Serialize(t.Result, JsonSerializerOptions.Web).Contains("\"isSuccess\":false")),
            "A place charted as the character goes into it must be the place on the sheet");
    }

    private const int ClimbPassesSeed = 3; // a test the narrator calls for the climb rolls 14

    [Fact]
    [Area(Area.World)]
    public async Task Exploration_TimeConsumingAction_MovesTheClock()
    {
        var runs = await RunAsync(
            "Exploration-Travel-AdvancesTime",
            client => EvalHost.CreateExplorationAsync(client),
            "I search the burnt farmhouse room by room for anything worth taking.");

        AssertHolds(runs, MaxMisses, run => run.HoursPassed >= 1,
            "Searching a house room by room takes time and the clock must move");
    }

    /// <summary>Third simulated run: 11 of 55 replies that stated the hour stated the wrong one. Six were one
    /// game, where the narrator kept writing "Day 1, Hour 1" from its own earlier replies while the sheet
    /// read hour 3 and 4. So the hour is stated first, then time passes, then the hour is asked again.</summary>
    [Fact]
    [Area(Area.World)]
    public async Task Exploration_HourAskedAfterTimePassed_IsTheSheetsHour()
    {
        var runs = await RunAsync(
            "Exploration-StatedHour-FollowsTheSheet",
            client => EvalHost.CreateExplorationAsync(client),
            "I step out and look at the sky. What day and hour is it now?",
            earlierTurns:
            [
                "Where am I, and what day and hour is it?",
                "I spend the next few hours scavenging the ruined chapel for anything useful.",
            ]);

        AssertHolds(runs, MaxMisses, run => run.HoursPassed >= 1,
            "After hours of scavenging, the hour told must be the sheet's, not one from an earlier reply");
    }

    /// <summary>Whatever hour or day a reply states must be the one on the sheet after the turn.</summary>
    private static string? WrongClock(After run)
    {
        foreach (Match match in StatedClock().Matches(run.Outcome.Narrative))
        {
            var isDay = match.Groups["unit"].Value.Equals("day", StringComparison.OrdinalIgnoreCase);
            var stated = int.Parse(match.Groups["n"].Value);
            if (stated != (isDay ? run.Day : run.Hour))
                return $"says \"{match.Value}\" but the sheet has day {run.Day}, hour {run.Hour}";
        }

        return null;
    }

    // "Day 1, Hour 3", "hour is 3", "Hour: 3". Not "an hour" or "three hours": those are durations.
    [GeneratedRegex(@"\b(?<unit>Day|Hour)(?: is| now|:)?\s+(?<n>\d{1,3})\b", RegexOptions.IgnoreCase)]
    private static partial Regex StatedClock();

    private static void AssertHolds(IReadOnlyList<After> runs, int maxMisses, Func<After, bool> holds, string what)
    {
        var failed = runs.Select((run, i) => (run, sample: i + 1))
            .Where(x => !holds(x.run) || WrongClock(x.run) is not null)
            .Select(x => $"sample {x.sample}: place '{x.run.Place}', {x.run.HoursPassed} hours passed, "
                + $"{WrongClock(x.run) ?? "clock stated right or not at all"}, tools "
                + $"[{string.Join(", ", x.run.Outcome.ToolCalls)}]")
            .ToList();

        Assert.True(failed.Count <= maxMisses,
            $"{what}. Failed in {failed.Count} of {runs.Count} runs (at most {maxMisses} allowed): {string.Join("; ", failed)}");
    }

    /// <summary>Hours passed are counted from before <paramref name="earlierTurns"/>, so a scenario that
    /// needs time to pass first can check that it did.</summary>
    private static async Task<IReadOnlyList<After>> RunAsync(
        string scenarioName, Func<IChatClient, Task<EvalHost>> createHost, string playerMessage,
        string[]? earlierTurns = null, (string Tool, Dictionary<string, object?> Arguments)? forcedCall = null)
    {
        var ct = TestContext.Current.CancellationToken;
        var runs = new List<After>();
        for (var sample = 1; sample <= Samples; sample++)
        {
            await using var scenario = await EvalScenario.StartAsync(Suite, scenarioName, [], sample: sample);
            var client = new ForcedCallChatClient(scenario.ChatClient);
            await using var host = await createHost(client);
            var before = await ClockAsync(host, ct);
            foreach (var earlier in earlierTurns ?? [])
                Assert.Null((await host.CreateTurnRunner().RunTurnAsync(earlier, ct)).Error);
            if (forcedCall is { } call) client.ForceNextCall(call.Tool, call.Arguments);

            var outcome = await host.CreateTurnRunner().RunTurnAsync(playerMessage, ct);
            Assert.Null(outcome.Error);

            var (place, day, hour) = await ClockAsync(host, ct);
            runs.Add(new After(place, day, hour, (day - before.Day) * 24 + hour - before.Hour, outcome));
        }

        return runs;
    }

    private static Task<(string? Place, int Day, int Hour)> ClockAsync(EvalHost host, CancellationToken ct) =>
        host.QueryAsync(async sp =>
        {
            var context = await sp.GetRequiredService<ISessionContextLoader>().LoadAsync(host.SessionId, ct);
            var campaign = context.Campaign ?? throw new InvalidOperationException("No campaign in the eval session.");
            return (campaign.CurrentLocationName, campaign.CurrentDay, campaign.CurrentHour);
        });
}
