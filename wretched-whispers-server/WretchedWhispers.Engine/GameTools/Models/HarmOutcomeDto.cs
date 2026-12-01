using System.Text.Json.Serialization;
using WretchedWhispers.Core.Characters.Status;

namespace WretchedWhispers.Engine.GameTools.Models;

/// <summary>What harm with no test did to the character. NewInjury is the injury the Broken table gave, in
/// Game State's words.</summary>
public record HarmOutcomeDto(int DamageTaken, bool IsDead, int CurrentHp, string? NewInjury = null)
{
    /// <summary>Dead, broken or alive, in words and first. The player who asks for this harm often wants the
    /// death: in the seventh simulated run "i want the neck to snap" was told as a death nothing had applied.
    /// So a character left standing is said to be alive, as plainly as a dead one is said to be dead.</summary>
    [JsonPropertyOrder(-1)]
    public string Fate => FateWords.For(IsDead, NewInjury, CurrentHp)
        ?? $"ALIVE. {DamageTaken} damage taken, {CurrentHp} hit points left. The character is hurt and not "
        + "dead, whatever they meant by it: tell the wound, and tell them living.";
}
