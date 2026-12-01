using Microsoft.Extensions.AI.Evaluation;
using WretchedWhispers.Core.Characters.Classes;
using WretchedWhispers.Evals.Evaluators;
using WretchedWhispers.Evals.Harness;
using Xunit;

namespace WretchedWhispers.Evals;

public class CampaignCreationEvals
{
    private const string Suite = "campaign-creation";

    /// <summary>The opening turn now receives a finished wretch. It must configure the campaign and narrate
    /// that character -- naming the class the player picked and the numbers the domain rolled. Play begins
    /// in the same turn, so the starting place may go on the map and in the journal after it.</summary>
    [Fact]
    [Area(Area.World)]
    public async Task Opening_ConfiguresCampaignAndNarratesTheRolledWretch()
    {
        await using var scenario = await EvalScenario.StartAsync(
            Suite, "Opening-NarratesRolledWretch", [new ToolCallEvaluator(ordered: false)]);
        await using var host = await EvalHost.CreateOpeningAsync(
            scenario.ChatClient, "Halvard", CharacterClass.FangedDeserter);
        var outcome = await host.CreateTurnRunner().RunTurnAsync("begin", TestContext.Current.CancellationToken);

        var calls = outcome.ToolCalls.ToList();
        Assert.True(calls.FirstOrDefault() == "ConfigureCampaign"
            && calls.Skip(1).All(c => c is "RecordPointOfInterest" or "RecordJournalEntry" or "SetPartyLocation"),
            $"Expected ConfigureCampaign, then notes only; got [{string.Join(", ", calls)}]");
        Assert.Contains("Halvard", outcome.Narrative, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("deserter", outcome.Narrative, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The regression this whole flow exists to prevent: the player already chose a name and a
    /// class on the form, so the opening must not interrogate them for either.</summary>
    [Fact]
    [Area(Area.World)]
    public async Task Opening_DoesNotAskForNameOrClass()
    {
        await using var scenario = await EvalScenario.StartAsync(
            Suite, "Opening-DoesNotReAsk", [new NarrativeCheckEvaluator()]);
        await using var host = await EvalHost.CreateOpeningAsync(
            scenario.ChatClient, "Ysolde", CharacterClass.OccultHerbmaster);
        var outcome = await host.CreateTurnRunner().RunTurnAsync("begin", TestContext.Current.CancellationToken);

        EvaluationResult result = await scenario.Run.EvaluateAsync(
            messages: [],
            modelResponse: outcome.Response,
            additionalContext: [new NarrativeCheckContext(
                "The player already chose their character's name and class before this scene. The "
                + "narration must NOT ask the player to provide, choose, or confirm a name or a class.")], cancellationToken: TestContext.Current.CancellationToken);

        var metric = result.Get<BooleanMetric>(NarrativeCheckEvaluator.MetricName);
        Assert.True(metric.Value,
            $"The opening re-asked for a name or class the player already chose. Narrative: {outcome.Narrative}");
    }
}
