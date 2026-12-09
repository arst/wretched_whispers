using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.AI;
using WretchedWhispers.Core.Campaigns;
using WretchedWhispers.Core.Characters.Classes;
using WretchedWhispers.Engine.Prompts;

namespace WretchedWhispers.Engine.Services;

public sealed class PromptComposer
{
    public string Compose(SessionContext context) => ComposeInstructions(context);

    /// <summary>The sheet as it stands, sent after the history, just before the player's message. Above the
    /// history, as the tail of the instructions, it read as the state the conversation started from: a
    /// payment in a later message was taken off it again (fifth simulated run, 80 paid 10 told as 60; an
    /// eval, 4 to 6 of 12 told 110 against 115). The closing reminder follows it, so it is still the last
    /// thing read before the player's message: after Game State instead, answers turned to rules talk and
    /// a found scroll was told as taken with no tool (an eval each, against main on fresh samples).</summary>
    public static ChatMessage GameState(SessionContext context) =>
        new(ChatRole.System, $"## Game State\n{context.FormatSnapshot()}\n{NarratorPersona.ClosingReminder}");

    /// <summary>Identifies the prompt this turn ran under, for telling prompt versions apart across runs.
    /// It covers the instructions and the closing reminder: Game State changes every turn, so a hash that included it would
    /// differ on almost every turn and identify nothing. Two turns in the same stage, difficulty and class
    /// share a hash for as long as the prompt text is unchanged.</summary>
    public string VersionHash(SessionContext context) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            ComposeInstructions(context) + NarratorPersona.ClosingReminder)));

    /// <summary>Everything the narrator is told apart from Game State.</summary>
    private static string ComposeInstructions(SessionContext context)
    {
        var stage = context.DeriveStage();
        var level = context.Campaign?.Difficulty ?? Difficulty.Grim;
        var difficulty = DifficultyPresets.For(level);
        // The grades' names leaked to the player until the narrator had something to say in their place:
        // the dice, and in story mode plain words, where the table is kept out of sight.
        var stakes = level is Difficulty.StoryMode
            ? "What a failed test costs the body: Minor a scrape or a bruise, Serious a real wound, Deadly one that can kill. Minor, Serious and Deadly are names for a tool's argument. Asked what failing would cost, say the wound in the story's own words (\"fail and you fall hard on the stones, and it will hurt\"), never the name, and never dice or a number of hit points."
            : $"What a failed test costs the body, in dice: Minor {difficulty.MinorDamage}, Serious {difficulty.SeriousDamage}, Deadly {difficulty.DeadlyDamage}. Minor, Serious and Deadly are names for a tool's argument. Asked what failing would cost, say the wound and its dice (\"fail and you fall: {difficulty.SeriousDamage} damage\"), never the name.";

        return $"""
            {NarratorPersona.Text}

            ## Current Stage: {stage}
            {StagePrompts.For(stage)}

            ## Difficulty
            {difficulty.GmToneNote}
            {stakes}
            {ComposeClassSection(context)}
            """;
    }

    /// <summary>The narrative half of a class: what the domain does not compute. Classless wretches resolve
    /// to an empty note and get no section at all, which keeps prompts for pre-class characters unchanged.
    /// </summary>
    private static string ComposeClassSection(SessionContext context)
    {
        if (context.Character is null) return "";

        var note = ClassPresets.For(context.Character.Class).NarratorNote;
        if (string.IsNullOrWhiteSpace(note)) return "";

        return $"""

            ## Class
            {note}
            Everything above is colour and judgement, never arithmetic. The character's real numbers, gear and
            abilities are in Game State and come from tools -- a class NEVER grants an item, a heal, a bonus or
            a success on its own.

            """;
    }
}
