using WretchedWhispers.Core.Campaigns;
using WretchedWhispers.Core.Characters.Abilities;
using WretchedWhispers.Core.Characters.Challenge;
using WretchedWhispers.Core.Characters.Possessions;
using WretchedWhispers.Core.Characters.Possessions.Scrolls;
using WretchedWhispers.Core.Dices;

namespace WretchedWhispers.Core.Characters;

public class CharacterService(ICharactersRepository charactersRepository, Dice dice)
{
    public async Task<ChallengeResult> ChallengePlayer(
        Guid characterId, Dr dr, AbilityKind ability, DifficultySettings settings,
        ChallengeConsequence consequenceOnFailure = ChallengeConsequence.None,
        bool spendOmenToLowerDr = false,
        CancellationToken ct = default)
    {
        var character = await charactersRepository.Get(characterId, ct);

        if (character is null) throw new InvalidOperationException($"Character with id {characterId} does not exist.");

        // A pending blessing is spent by this test whether it passes or fails.
        var blessingSpent = character.NextTestBonus > 0;
        var outcome = character.Challenge(dr, ability, dice, spendOmenToLowerDr: spendOmenToLowerDr);

        var consequence = new ConsequenceOutcome(0, null);
        var consequenceApplied = !outcome.IsSuccess && consequenceOnFailure is not ChallengeConsequence.None;
        if (consequenceApplied)
            consequence = character.SufferConsequence(consequenceOnFailure, settings, dice);

        // A spent omen or blessing must persist even when the test succeeds.
        if (spendOmenToLowerDr || blessingSpent || consequenceApplied)
            await charactersRepository.Save(character, ct);

        return new ChallengeResult(
            outcome, consequence.Damage, character.IsDead, character.Hp.Current, consequence.Injury,
            spendOmenToLowerDr ? character.Omens.Count : null);
    }

    /// <summary>Harm with no test before it: what the character does to themselves or walks into knowingly.
    /// The damage is rolled for the severity as a failed test's is.</summary>
    public async Task<HarmResult> Harm(
        Guid characterId, ChallengeConsequence severity, DifficultySettings settings, CancellationToken ct = default)
    {
        var character = await charactersRepository.Get(characterId, ct);
        if (character is null) throw new InvalidOperationException($"Character with id {characterId} does not exist.");

        var harm = character.SufferConsequence(severity, settings, dice);
        await charactersRepository.Save(character, ct);
        return new HarmResult(harm.Damage, character.IsDead, character.Hp.Current, harm.Injury);
    }

    /// <summary>Uses one unit of an item the character carries and saves the result. Takes the loaded
    /// character rather than its id: the caller has already resolved the item on that instance.</summary>
    public async Task<ItemUseOutcome> UseItem(Character character, Guid itemId, bool swallowed = false,
        CancellationToken ct = default)
    {
        var outcome = character.UseItem(itemId, dice, swallowed);
        await charactersRepository.Save(character, ct);
        return outcome;
    }

    public async Task<int> FindSilver(Character character, SilverFind find, CancellationToken ct = default)
    {
        var silver = character.FindSilver(find, dice);
        await charactersRepository.Save(character, ct);
        return silver;
    }

    public async Task<Scroll> AddScroll(Guid characterId, ScrollSchool school, CancellationToken ct = default)
    {
        var character = await charactersRepository.Get(characterId, ct);
        if (character is null) throw new InvalidOperationException($"Character with id {characterId} does not exist.");

        var scroll = character.AddScroll(school, dice);
        await charactersRepository.Save(character, ct);
        return scroll;
    }

    public async Task<GettingBetterOutcome> GetBetter(Guid characterId, bool allowAbilityLoss, CancellationToken ct = default)
    {
        var character = await charactersRepository.Get(characterId, ct);
        if (character is null) throw new InvalidOperationException($"Character with id {characterId} does not exist.");

        var outcome = character.GetBetter(dice, allowAbilityLoss);
        await charactersRepository.Save(character, ct);
        return outcome;
    }
}
