using System.ComponentModel;
using WretchedWhispers.Core.Characters.Status;
using WretchedWhispers.Core.Encounters;

namespace WretchedWhispers.Engine.GameTools.Models;

public sealed record ScrollHitDto(string Adversary, int Damage, bool Killed);

[Description("What one scroll casting did. Everything numeric here has ALREADY been applied to the game state.")]
public sealed record CastOutcomeDto(
    [property: Description("True when the scroll's power went off")] bool Succeeded,
    [property: Description("Why it did not: 'Fizzle' is a failed casting; anything else means no casting happened")] string Reason,
    [property: Description("The scroll that was cast")] string? Scroll,
    [property: Description("What the power does, on a success. Narrate this. Numbers it names that are not in the fields below changed nothing in the game state")] string? Effect,
    [property: Description("Hit points the caster lost to a fizzle")] int HpLost,
    [property: Description("The injury a fizzle gave when its cost broke the caster; null otherwise")] string? NewInjury,
    [property: Description("Hit points the caster regained")] int HpHealed,
    [property: Description("When above 0: the caster's next test is easier by this much")] int NextTestBonus,
    [property: Description("Adversaries of the current fight the power harmed, with the damage each took. Empty when the power harms no one or there is no fight")] IReadOnlyList<ScrollHitDto> AdversariesHit,
    [property: Description("The caster's hit points after the casting")] int CurrentHp,
    [property: Description("True when the fizzle killed the caster")] bool IsDead,
    [property: Description("What became of an omen asked for on this casting; null when none was asked for")] string? Omen)
{
    /// <summary>Dead or broken, in words, as the first thing in the result. See <see cref="FateWords"/>.</summary>
    [System.Text.Json.Serialization.JsonPropertyOrder(-1)]
    public string? Fate => WretchedWhispers.Core.Characters.Status.FateWords.For(IsDead, NewInjury, CurrentHp);

    public static CastOutcomeDto From(ScrollCastResult result, bool omenAsked) => new(
        result.Outcome.Succeeded, result.Outcome.Reason, result.Outcome.PowerKey, result.Outcome.Effect,
        result.Outcome.HpLost, result.Outcome.NewInjury?.DisplayName(),
        result.Outcome.HpHealed, result.Outcome.NextTestBonus,
        result.Hits.Select(h => new ScrollHitDto(h.AdversaryName, h.Damage, h.Killed)).ToList(),
        result.CasterHp, result.CasterDead,
        // A casting that was refused names no scroll, and its test was never rolled.
        !omenAsked ? null
        : result.Outcome.PowerKey is null ? "No omen was spent: no casting happened. The omens are as they were."
        : $"One omen was spent on this casting. Omens left: {result.CasterOmens}.");
}
