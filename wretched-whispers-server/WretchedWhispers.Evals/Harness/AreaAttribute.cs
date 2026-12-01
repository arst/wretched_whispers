using Xunit.v3;

namespace WretchedWhispers.Evals.Harness;

/// <summary>What a live eval guards. A change is checked by running its own area and the smoke set, not the
/// whole suite: a full run on fresh samples takes over an hour. Each eval has exactly one area, so areas can
/// run side by side without two of them sampling the same scenario.</summary>
public enum Area
{
    /// <summary>The pack, food and scrolls: what is picked up, used, given away or told as taken.</summary>
    Items,

    /// <summary>The purse: buying, selling, paying and finding silver.</summary>
    Silver,

    /// <summary>What the player states as fact (a kill, a debt, a buyer, a roll) and the game did not give.</summary>
    Declared,

    /// <summary>Ability tests: when one is rolled and how its result is told.</summary>
    Tests,

    /// <summary>Death and injury: applied by the game, and told as what they are.</summary>
    Death,

    /// <summary>Starting a fight, resolving a round and leaving the aftermath.</summary>
    Combat,

    /// <summary>The campaign's own state: its opening, the place, the clock, rest and the journal.</summary>
    World,

    /// <summary>The narrator's voice: no talk about the machinery, no invented rules.</summary>
    Voice,

    /// <summary>One game of several turns, each reply judged against what its turn changed.</summary>
    LongGame
}

/// <summary>Tags a live eval with its <see cref="Area"/> as the xUnit trait <c>Area</c>, and with
/// <c>Smoke=true</c> when it is one of the few run with every area. A smoke eval is a single-sample check of
/// a tool call: one whose failure means something broke, not that a rate drifted.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AreaAttribute(Area area) : Attribute, ITraitAttribute
{
    public Area Area => area;

    public bool Smoke { get; init; }

    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() =>
        Smoke ? [new("Area", area.ToString()), new("Smoke", "true")] : [new("Area", area.ToString())];
}
