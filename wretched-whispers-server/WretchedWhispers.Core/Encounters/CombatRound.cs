using WretchedWhispers.Core.Characters;
using WretchedWhispers.Core.Characters.Cast;
using WretchedWhispers.Core.Characters.Challenge;
using WretchedWhispers.Core.Characters.Combat;

namespace WretchedWhispers.Core.Encounters;

/// <summary>The player's declared action for one combat round. 'Other' means the player's action was
/// already resolved by a different tool this turn (scroll, item) — the round still runs retaliation.</summary>
public enum PlayerRoundAction { Attack, Flee, Other }

/// <summary>Pre-declared omen spend for one combat round. One omen per round at most.</summary>
public enum CombatOmenUse { None, MaxDamage, ReduceDamageTaken }

public enum EncounterEndReason { None, AllDefeated, PlayerFled, PlayerDead }

public sealed record AdversaryRetaliation(string AdversaryName, DefenceOutcome Outcome);

/// <summary>Everything that happened in one domain-resolved combat round, in resolution order:
/// player action, adversary retaliation, morale flights, and whether the encounter ended.
/// PlayerCurrentHp/PlayerBroken carry the player's post-round condition so the model narrates the
/// domain truth: PlayerBroken (dropped to 0, survived the Broken table with an injury, came round with
/// a few hit points) is ALIVE, not dead.</summary>
public sealed record CombatRoundOutcome(
    AttackOutcome? PlayerAttack,
    string? PlayerAttackTarget,
    ChallengeOutcome? FleeAttempt,
    IReadOnlyList<AdversaryRetaliation> Retaliations,
    IReadOnlyList<string> AdversariesFledThisRound,
    bool EncounterEnded,
    EncounterEndReason EndReason,
    int PlayerCurrentHp,
    bool PlayerBroken,
    // What is left of the adversary the player attacked, after the whole round (its morale included).
    HitPoints? PlayerAttackTargetHp = null,
    bool PlayerAttackTargetFled = false,
    // The omens left when the round spent one; null when it spent none.
    int? PlayerOmensLeft = null);

/// <summary>What a scroll did to one adversary of the fight in progress.</summary>
public sealed record ScrollHit(string AdversaryName, int Damage, bool Killed);

/// <summary>A casting, every adversary its power reached, and the caster's condition afterwards: a fizzle
/// costs hit points and can kill. <paramref name="CasterOmens"/> is what is left after an omen eased it.</summary>
public sealed record ScrollCastResult(
    CastOutcome Outcome, IReadOnlyList<ScrollHit> Hits, int CasterHp, bool CasterDead, int CasterOmens);
