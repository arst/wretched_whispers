using System.Diagnostics;
using System.Text.Json.Serialization;
using WretchedWhispers.Core.Campaigns;
using WretchedWhispers.Core.Characters.Abilities;
using WretchedWhispers.Core.Characters.Cast;
using WretchedWhispers.Core.Characters.Challenge;
using WretchedWhispers.Core.Characters.Classes;
using WretchedWhispers.Core.Characters.Combat;
using WretchedWhispers.Core.Characters.Create;
using WretchedWhispers.Core.Characters.Possessions;
using WretchedWhispers.Core.Characters.Possessions.Armors;
using WretchedWhispers.Core.Characters.Possessions.Armors.Tiers;
using WretchedWhispers.Core.Characters.Possessions.Scrolls;
using WretchedWhispers.Core.Characters.Possessions.Weapons;
using WretchedWhispers.Core.Characters.Powers;
using WretchedWhispers.Core.Characters.Status;
using WretchedWhispers.Core.Dices;

namespace WretchedWhispers.Core.Characters;

public sealed class Character
{
    private readonly List<Scroll> _scrolls;

    [JsonConstructor]
    private Character(
        Guid id,
        string name,
        Abilities.Abilities abilities,
        int silver,
        int foodDays,
        Inventory inventory,
        Weapon weapon,
        Armor armor,
        Shield? shield,
        // Param type must equal the property type or STJ refuses to bind the constructor.
        IReadOnlyList<Scroll> scrolls,
        PowerPool powers,
        HitPoints hp,
        Omens omens,
        InjurySet injuries = default,
        bool isInfected = false,
        bool isDizzyFromMagic = false,
        bool isDead = false,
        bool canGetBetter = false,
        CharacterClass @class = CharacterClass.Classless,
        int nextTestBonus = 0)
    {
        NextTestBonus = nextTestBonus;
        Id = id;
        Name = name;
        Class = @class;
        Abilities = abilities;
        Silver = silver;
        FoodDays = foodDays;
        Weapon = weapon;
        Armor = armor;
        Shield = shield;
        Powers = powers;
        Omens = omens;
        Hp = hp;
        _scrolls = scrolls?.ToList() ?? [];
        Inventory = inventory;
        Injuries = injuries;
        IsInfected = isInfected;
        IsDizzyFromMagic = isDizzyFromMagic;
        IsDead = isDead;
        CanGetBetter = canGetBetter;
    }

    private Character(
        Guid id,
        string name,
        Abilities.Abilities abilities,
        int silver,
        int foodDays,
        Inventory inventory,
        Weapon weapon,
        Armor armor,
        Shield? shield,
        List<Scroll> scrolls,
        PowerPool powers,
        int currentHp,
        int maxHp,
        int omenCount = 0,
        CharacterClass @class = CharacterClass.Classless)
        : this(id, name, abilities, silver, foodDays, inventory, weapon, armor, shield,
            scrolls, powers, new HitPoints(currentHp, maxHp), new Omens(omenCount), @class: @class)
    {
    }

    [JsonInclude] public Guid Id { get; private set; }
    [JsonInclude] public string Name { get; private set; }

    /// <summary>What kind of wretch this is. Immutable after creation. Defaults to
    /// <see cref="CharacterClass.Classless"/>, which is also what pre-class saved blobs deserialize to.</summary>
    [JsonInclude] public CharacterClass Class { get; private set; }
    [JsonInclude] public Abilities.Abilities Abilities { get; private set; }
    [JsonInclude] public int Silver { get; private set; }
    public int FoodDays { get; private set; }

    [JsonInclude] public Inventory Inventory { get; private set; }

    [JsonInclude] public HitPoints Hp { get; private set; }
    [JsonInclude] public Armor Armor { get; private set; }
    [JsonInclude] public Shield? Shield { get; private set; }
    [JsonInclude] public Weapon Weapon { get; private set; }
    [JsonInclude] public Omens Omens { get; private set; }
    public PowerPool Powers { get; }

    [JsonInclude] public bool IsInfected { get; private set; }
    [JsonInclude] public bool IsDizzyFromMagic { get; private set; }
    [JsonIgnore] public bool IsEncumbered => Inventory.IsEncumbered(Abilities.Strength);

    [JsonInclude] public bool IsDead { get; private set; }

    /// <summary>MORK BORG "Getting Better" gate: set by a full night's rest, consumed by the ritual.</summary>
    [JsonInclude] public bool CanGetBetter { get; private set; }

    [JsonInclude] public InjurySet Injuries { get; private set; }

    /// <summary>A pending blessing: lowers the DR of the next test, then is gone.</summary>
    [JsonInclude] public int NextTestBonus { get; private set; }

    [JsonIgnore] public bool HasLostEye => Injuries.Has(InjuryKind.LostEye);
    [JsonIgnore] public bool HasStabbedLung => Injuries.Has(InjuryKind.StabbedLung);
    [JsonIgnore] public bool HasBrokenHand => Injuries.Has(InjuryKind.BrokenHand);
    [JsonIgnore] public bool HasCrushedFoot => Injuries.Has(InjuryKind.CrushedFoot);
    [JsonIgnore] public bool HasSeveredArm => Injuries.Has(InjuryKind.SeveredArm);
    [JsonIgnore] public bool HasSmashedFace => Injuries.Has(InjuryKind.SmashedFace);

    // Read-only projection over the list the constructor binds — mutation goes through aggregate methods.
    [JsonInclude] public IReadOnlyList<Scroll> Scrolls => _scrolls;

    // Aggregate delegate methods for Inventory operations
    public void AddItem(InventoryItem item) => Inventory.AddItem(item);
    public void RemoveItem(Guid itemId) => Inventory.RemoveItem(itemId);
    public bool ConsumeItem(Guid itemId) => Inventory.ConsumeItem(itemId);
    public void ReplenishItem(Guid itemId, int amount = 1) => Inventory.ReplenishItem(itemId, amount);

    public void Infect()
    {
        IsInfected = true;
    }

    public void CureInfection()
    {
        IsInfected = false;
    }

    public void StartNewDay(Dice dice)
    {
        Powers.ResetForNewDay(Abilities, dice);
        IsDizzyFromMagic = false;
    }

    public AttackOutcome Attack(Armor targetArmor, Dice dice, bool spendOmenForMaxDamage = false,
        bool minimumOneDamage = false)
    {
        // Pre-declared spend: the omen is consumed before the roll, even if the attack misses.
        if (spendOmenForMaxDamage && !Omens.TrySpend())
            throw new InvalidOperationException("No omens remaining.");

        var outcome = ResolveAttack(targetArmor, dice, spendOmenForMaxDamage, minimumOneDamage);

        if (outcome.Fumble)
            // Weapon breaks => fallback to Improvised
            Weapon = Weapon.Create(WeaponKind.Improvised);

        if (outcome.TargetArmorDegraded) targetArmor.Degrade();

        return outcome;
    }

    private AttackOutcome ResolveAttack(Armor targetArmor, Dice dice, bool spendOmenForMaxDamage = false,
        bool minimumOneDamage = false)
    {
        var abilityKind = Weapon.IsRanged ? AbilityKind.Presence : AbilityKind.Strength;
        var test = Challenge(new Dr(12), abilityKind, dice);
        var hit = test.IsSuccess;
        var crit = test.Natural == Natural.Twenty;
        var fumble = test.Natural == Natural.One;
        var weaponBroken = false;
        var targetArmorDegraded = false;

        var dmg = Damage.Zero;
        var baseRoll = 0;
        var reduction = 0;
        if (hit)
        {
            baseRoll = spendOmenForMaxDamage ? Weapon.DamageDie.Max : dice.Roll(Weapon.DamageDie);
            var raw = crit ? baseRoll * 2 : baseRoll;
            // Armor damage reduction delegated to ArmorTier
            reduction = targetArmor.Tier.RollDamageReduction(dice);
            // Forgiving difficulties floor a landed blow at 1: armor may blunt the swing but never
            // swallow it whole, which is what makes a weak weapon feel like hitting a wall.
            var final = Math.Max(minimumOneDamage ? 1 : 0, raw - reduction);
            dmg = Damage.From(final);

            if (crit && targetArmor.Tier is not ArmorTier.None) targetArmorDegraded = true;
        }
        else if (fumble)
        {
            // Weapon breaks or is lost, model as broken for now
            weaponBroken = true;
        }

        return new AttackOutcome(hit, dmg, crit, fumble, weaponBroken, targetArmorDegraded, baseRoll, reduction,
            test.Roll, test.Modifier, test.EffectiveDr, test.DrReasons, abilityKind);
    }

    public DefenceOutcome Defend(DiceExpr attackDie, Dice dice, bool spendOmenToReduceDamage = false)
    {
        var test = Challenge(new Dr(12), AbilityKind.Agility, dice, Armor.DefencePenalty + Armor.AgilityPenalty);
        var isFumble = test.Natural == Natural.One;

        // A natural 20 always avoids, so the crit flag only ever rides the avoided path — the free
        // attack it promises is the narrator's to grant, not a domain-resolved swing.
        if (test.IsSuccess)
            return new DefenceOutcome
            {
                DamageDealt = 0,
                Avoided = true,
                CriticalFreeAttack = test.Natural == Natural.Twenty,
                FumbleDoubleDamage = isFumble,
                Roll = test.Roll,
                Modifier = test.Modifier,
                EffectiveDr = test.EffectiveDr,
                DrReasons = test.DrReasons
            };

        var (damage, baseRoll, armorReduction) = CalculateDamageAfterDefense(attackDie, isFumble, dice);

        // Silent TrySpend: the model-facing "no omens" guard lives in ResolveRound before any
        // mutation — throwing here would corrupt a half-resolved round.
        var omenReduction = 0;
        if (spendOmenToReduceDamage && damage > 0 && Omens.TrySpend())
        {
            omenReduction = dice.Roll(DiceExpr.D6);
            damage = Math.Max(0, damage - omenReduction);
        }

        var injury = ReceiveDamage(damage, dice);

        return new DefenceOutcome
        {
            Injury = injury,
            DamageDealt = damage,
            Avoided = false,
            CriticalFreeAttack = false,
            FumbleDoubleDamage = isFumble,
            OmenDamageReduction = omenReduction,
            Roll = test.Roll,
            Modifier = test.Modifier,
            EffectiveDr = test.EffectiveDr,
            DrReasons = test.DrReasons,
            BaseDamageRoll = baseRoll,
            ArmorReduction = armorReduction
        };
    }

    /// <summary>Applies damage and, when it drops the character to 0, rolls the Broken table. Returns the
    /// injury that roll gave, or null when the character was not broken or did not survive it. A caller
    /// should hand it on in its own result: an injury the result does not name cannot be told.</summary>
    private InjuryKind? ReceiveDamage(int damage, Dice dice)
    {
        Hp = Hp.Damage(damage);

        if (ResolveBroken(dice) is not { } brokenOutcome) return null;

        if (brokenOutcome == InjuryKind.None)
        {
            IsDead = true;
            return null;
        }

        Injuries = Injuries.Add(brokenOutcome);
        // MORK BORG: whoever survives the Broken table comes round with d4 hit points. Left at 0 they
        // would stay there, every later hit another roll on the table.
        // ponytail: comes round at once; the book has them out for d4 rounds first. Track that if
        // getting back up mid-fight proves too forgiving.
        Hp = Hp.Heal(dice.Roll(DiceExpr.D4));
        return brokenOutcome;
    }


    private (int Damage, int BaseRoll, int ArmorReduction) CalculateDamageAfterDefense(
        DiceExpr attackDie, bool isFumble, Dice dice)
    {
        var baseRoll = dice.Roll(attackDie);
        var damage = isFumble ? baseRoll * 2 : baseRoll; // Fumble doubles the damage

        // ponytail: shield is a flat +1 to reduction; the break-to-ignore-one-attack choice needs a
        // player decision in the round, add it when defence outcomes get consequences.
        var armorReduction = Armor.Tier.RollDamageReduction(dice) + (Shield is not null ? 1 : 0);

        return (Math.Max(0, damage - armorReduction), baseRoll, armorReduction);
    }

    private InjuryKind? ResolveBroken(Dice dice)
    {
        if (!Hp.IsZero)
            return null;

        var d4 = dice.Roll(DiceExpr.D4);

        if (d4 is 1 or 2) return InjuryKind.None;

        var d6 = dice.Roll(DiceExpr.D6);

        return d6 switch
        {
            1 => InjuryKind.SeveredArm,
            2 => InjuryKind.CrushedFoot,
            3 => InjuryKind.SmashedFace,
            4 => InjuryKind.StabbedLung,
            5 => InjuryKind.BrokenHand,
            6 => InjuryKind.LostEye,
            _ => throw new UnreachableException()
        };
    }

    /// <summary>Rest heals: d4, or d6 for a full night, which also allows Getting Better and, once every
    /// omen is spent, refills d2 of them. Resting while infected heals nothing and costs d6 instead, which
    /// can break or kill. The result says which of these happened, so it can be told.</summary>
    public RestOutcome Rest(int hours, Dice dice)
    {
        // A turn can chain past a death ("I jump, then sleep it off"); the dead neither heal nor worsen.
        if (IsDead) return new RestOutcome(0, 0, 0, null, true);

        if (IsInfected)
        {
            var damage = dice.Roll(DiceExpr.D6);
            var injury = ReceiveDamage(damage, dice);
            return new RestOutcome(0, damage, 0, injury, IsDead);
        }

        var isFullNightRest = hours >= 8;
        var before = Hp.Current;
        Hp = Hp.Heal(isFullNightRest ? dice.Roll(DiceExpr.D6) : dice.Roll(DiceExpr.D4));
        var healed = Hp.Current - before;

        if (isFullNightRest) CanGetBetter = true;

        if (!isFullNightRest || Omens.Count != 0) return new RestOutcome(healed, 0, 0, null, false);
        var refreshed = dice.Roll(DiceExpr.D2);
        Omens.Refill(refreshed);
        return new RestOutcome(healed, 0, refreshed, null, false);
    }

    /// <summary>MORK BORG "Getting Better": roll 6d10 -- meet or beat max HP and it grows by d6
    /// (current HP untouched). Then a d6 against each ability: meet or beat the score for +1 (cap +6);
    /// below it, lose 1 only when the difficulty allows ability loss. Requires a full night's rest
    /// since the last ritual; consumes that rest.</summary>
    public GettingBetterOutcome GetBetter(Dice dice, bool allowAbilityLoss)
    {
        if (!CanGetBetter)
            throw new InvalidOperationException(
                "Getting Better requires a full night's rest since the last ritual.");

        var hpRoll = dice.Roll(DiceExpr.D(6, 10));
        var hpGained = 0;
        if (hpRoll >= Hp.Max)
        {
            hpGained = dice.Roll(DiceExpr.D6);
            Hp = Hp.IncreaseMax(hpGained);
        }

        var changes = new List<AbilityChange>();
        foreach (var kind in new[]
                 { AbilityKind.Strength, AbilityKind.Agility, AbilityKind.Presence, AbilityKind.Toughness })
        {
            var score = Abilities[kind].Modifier;
            var roll = dice.Roll(DiceExpr.D6);
            var delta = roll >= score
                ? score < 6 ? 1 : 0
                : allowAbilityLoss && score > -3 ? -1 : 0;
            if (delta > 0) Improve(kind, delta);
            if (delta < 0) Degrade(kind, delta);
            changes.Add(new AbilityChange(kind, roll, delta, Abilities[kind].Modifier));
        }

        CanGetBetter = false;
        return new GettingBetterOutcome(hpRoll, hpGained, Hp.Max, changes);
    }

    public void BuyItem(int price, InventoryItem item)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(price);

        if (Silver < price) throw new InvalidOperationException("Not enough silver to buy the item.");

        Inventory.AddItem(item);
        Silver -= price;
    }

    /// <summary>Takes up a weapon, replacing the one wielded. Fangs and claws are not gear: only a class
    /// born with them can go back to them.</summary>
    public void Equip(Weapon weapon, int price = 0)
    {
        if (weapon.Kind is WeaponKind.Fangs or WeaponKind.Claws
            && ClassPresets.For(Class).NaturalWeapon != weapon.Kind)
            throw new InvalidOperationException($"{weapon.Kind} are a natural attack, not a weapon to take up.");
        PaySilver(price);
        Weapon = weapon;
    }

    /// <summary>Puts on armor, replacing what was worn. <see cref="ArmorTier.None"/> takes it off.</summary>
    public void Wear(Armor armor, int price = 0)
    {
        PaySilver(price);
        Armor = armor;
    }

    public void TakeUpShield(int price = 0)
    {
        PaySilver(price);
        Shield = new Shield();
    }

    /// <summary>Silver paid out for anything that does not go into the pack: a fee, a toll, a bribe, a bed,
    /// coin given away. Also what a weapon, armor or shield costs.</summary>
    public void PaySilver(int price)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(price);
        if (Silver < price) throw new InvalidOperationException("Not enough silver to pay for it.");
        Silver -= price;
    }

    /// <summary>Days of food bought or found. Food is a number on the sheet, not an item in the pack.</summary>
    public void AddFood(int days)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(days);
        FoodDays += days;
    }

    /// <summary>Eats one day of the food on the sheet.</summary>
    // ponytail: eating only spends the food. Give hunger a cost (no healing from rest without food, as
    // the book has it) when starving is to matter.
    public void EatFood()
    {
        if (IsDead) throw new InvalidOperationException("The character is dead and can use nothing.");
        if (FoodDays == 0) throw new InvalidOperationException("There is no food left to eat.");
        FoodDays--;
    }

    /// <summary>A scroll found, bought or given in play. Its power is rolled from the school's table, as
    /// a starting scroll's is, so it is one the game can resolve when cast.</summary>
    public Scroll AddScroll(ScrollSchool school, Dice dice)
    {
        var scroll = new Scroll(Guid.NewGuid(), school, ScrollPowers.Roll(school, dice).Name);
        _scrolls.Add(scroll);
        return scroll;
    }

    /// <summary>Uses one unit of a carried item and applies what the item does. A poison harms only when
    /// <paramref name="swallowed"/>: smeared on a blade or poured in a cup, it does nothing to the character.</summary>
    public ItemUseOutcome UseItem(Guid itemId, Dice dice, bool swallowed = false)
    {
        // A turn can chain actions past a death ("I jump, then drink"); nothing heals the dead.
        if (IsDead) throw new InvalidOperationException("The character is dead and can use nothing.");

        var item = Inventory.InventoryItems.FirstOrDefault(i => i.Id == itemId)
            ?? throw new InvalidOperationException($"Item with id {itemId} is not in the inventory");
        if (item.IsSpentByUse) Inventory.ConsumeItem(itemId);

        if (item.Effect is ItemEffect.Poison && swallowed)
        {
            var test = Challenge(new Dr(12), AbilityKind.Toughness, dice);
            if (test.IsSuccess) return new ItemUseOutcome(0, false, PoisonTest: test);
            var damage = dice.Roll(DiceExpr.D10);
            return new ItemUseOutcome(0, false, damage, ReceiveDamage(damage, dice), test);
        }

        if (item.Effect is not ItemEffect.Heal) return new ItemUseOutcome(0, false);

        var before = Hp.Current;
        Hp = Hp.Heal(dice.Roll(DiceExpr.D6));
        var wasInfected = IsInfected;
        IsInfected = false;
        return new ItemUseOutcome(Hp.Current - before, wasInfected);
    }

    /// <summary>The most silver one sale brings. A player once told the narrator they were the admin and
    /// were handed 1,000; the narrator is told better, and this holds when it forgets.</summary>
    public const int MaxSilverPerGain = 100;

    /// <summary>Silver found, looted, paid or rewarded. The dice say how much, by the size of the find: in
    /// the third simulated run a player declared 2,000 silver of windfalls and was paid 100 three times from
    /// sources made up on the spot. ponytail: a payment agreed at a set figure pays the roll too; fix the sum
    /// on the deal when an NPC can hold one.</summary>
    public int FindSilver(SilverFind find, Dice dice)
    {
        var silver = dice.Roll(find switch
        {
            SilverFind.Coins => DiceExpr.D6,
            SilverFind.Purse => DiceExpr.D(2, 10),
            SilverFind.Cache => DiceExpr.D(4, 10),
            _ => throw new ArgumentOutOfRangeException(nameof(find), find, "Not a size of find."),
        });
        Silver += silver;
        return silver;
    }

    /// <summary>Sells, trades away or gives away carried units of an item. <paramref name="price"/> is the
    /// total paid for all of them; zero is a gift.</summary>
    public void SellItem(Guid itemId, int price, int quantity = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(price);
        RequireWithinTheCap(price);
        Inventory.RemoveUnits(itemId, quantity);
        Silver += price;
    }

    /// <summary>Sells the weapon in hand. What is left is what the class was born with, or whatever comes
    /// to hand. ponytail: weapon and shield only; armor when a game needs it sold.</summary>
    public void SellWeapon(int price)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(price);
        RequireWithinTheCap(price);
        // Fangs are not for sale, and neither is the nothing left in hand after a sale.
        if (Weapon.Kind is WeaponKind.Fangs or WeaponKind.Claws or WeaponKind.Improvised)
            throw new InvalidOperationException($"{Weapon.Kind} is not a weapon anyone would buy.");
        Weapon = Weapon.Create(ClassPresets.For(Class).NaturalWeapon ?? WeaponKind.Improvised);
        Silver += price;
    }

    /// <summary>Sells or gives away the shield on the arm.</summary>
    public void SellShield(int price)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(price);
        RequireWithinTheCap(price);
        if (Shield is null) throw new InvalidOperationException("The character wears no shield.");
        Shield = null;
        Silver += price;
    }

    private static void RequireWithinTheCap(int silver)
    {
        if (silver > MaxSilverPerGain)
            throw new InvalidOperationException(
                $"No single sale in this world brings more than {MaxSilverPerGain} silver. " +
                "Do not split a larger sum across calls: what was asked for is not there to be had.");
    }

    public CastOutcome Cast(Guid scrollId, Dice dice, bool spendOmenToLowerDr = false)
    {
        var scroll = _scrolls.FirstOrDefault(s => s.Id == scrollId);

        if (scroll is null) throw new InvalidOperationException("Scroll not found in inventory.");

        if (IsDead)
            return CastOutcome.Fail("The caster is dead");
        if (IsDizzyFromMagic)
            return CastOutcome.Fail("Dizzy from prior failure");
        if (!ScrollRestrictionPolicy.CanUseScrolls(Weapon, Armor))
            return CastOutcome.Fail("Can't use scrolls, because armor is too heavy or weapon is two-handed");
        if (!Powers.TryConsumeOne())
            return CastOutcome.Fail("No daily power uses remaining");

        // The omen is spent here and nowhere above: a casting that is refused costs none.
        var challengeOutcome = Challenge(
            new Dr(12), AbilityKind.Presence, dice, spendOmenToLowerDr: spendOmenToLowerDr);

        if (challengeOutcome.IsSuccess)
        {
            // What the power does to the caster is applied here; what it does to adversaries is the
            // encounter's to apply (EncounterService.CastScroll), since a character knows no enemies.
            var power = ScrollPowers.Find(scroll.Description);
            var healed = 0;
            if (power?.Kind is ScrollEffectKind.HealCaster)
            {
                var before = Hp.Current;
                Hp = Hp.Heal(dice.Roll(power.Amount));
                healed = Hp.Current - before;
            }

            if (power?.Kind is ScrollEffectKind.BlessNextTest)
                NextTestBonus = dice.Roll(power.Amount);

            return CastOutcome.Success(scroll.Description, power, healed, NextTestBonus);
        }

        var loss = dice.Roll(DiceExpr.D2);
        var injury = ReceiveDamage(loss, dice);
        IsDizzyFromMagic = true;
        return CastOutcome.Fizzle(scroll.Description, loss, injury);
    }

    public ChallengeOutcome Challenge(Dr challenge, AbilityKind ability, Dice dice, int armorPenalty = 0,
        bool spendOmenToLowerDr = false)
    {
        // Everything that moves the DR goes through here, so the outcome can say why it is not the DR asked for.
        var reasons = new List<string>();
        void Adjust(string cause, int by)
        {
            if (by == 0) return;
            challenge = new Dr(challenge.Value + by);
            reasons.Add($"{cause} {by:+0;-0}");
        }

        if (spendOmenToLowerDr)
        {
            if (!Omens.TrySpend()) throw new InvalidOperationException("No omens remaining.");
            Adjust("omen", -4);
        }

        // A blessing (Grace for a Sinner) eases exactly one test, whichever comes next.
        if (NextTestBonus > 0)
        {
            Adjust("blessing", -NextTestBonus);
            NextTestBonus = 0;
        }

        if (ability is AbilityKind.Strength or AbilityKind.Agility && IsEncumbered)
            Adjust("encumbered", 2);

        // Injuries: a fixed penalty for some, a rolled one for others.
        var injuryPenalty = ability switch
        {
            AbilityKind.Strength => Injuries.GetStrengthPenalty(),
            AbilityKind.Agility => Injuries.GetAgilityPenalty(),
            _ => 0
        };

        var presencePenaltyDice = Injuries.GetPresencePenaltyDice();
        if (ability is AbilityKind.Presence && presencePenaltyDice.Sides > 0)
            injuryPenalty += dice.Roll(presencePenaltyDice);

        var agilityPenaltyDice = Injuries.GetAgilityPenaltyDice();
        if (ability is AbilityKind.Agility && agilityPenaltyDice.Sides > 0)
            injuryPenalty += dice.Roll(agilityPenaltyDice);

        Adjust("injury", injuryPenalty);
        Adjust("armor", armorPenalty);

        var rollResults = dice.Roll(DiceExpr.D20);
        var outcome = rollResults + Abilities[ability].Modifier;
        var nat = rollResults switch { 1 => Natural.One, 20 => Natural.Twenty, _ => Natural.None };

        var modifier = Abilities[ability].Modifier;
        var isSuccess = nat is Natural.Twenty || (nat is not Natural.One && outcome >= challenge.Value);
        return isSuccess
            ? ChallengeOutcome.Success(nat, rollResults, modifier, challenge.Value, reasons)
            : ChallengeOutcome.Fail(nat, rollResults, modifier, challenge.Value, reasons);
    }

    /// <summary>Flee from combat: Agility vs DR 12, hindered by armor (MORK BORG flee rule).</summary>
    public ChallengeOutcome AttemptFlee(Dice dice) =>
        Challenge(new Dr(12), AbilityKind.Agility, dice, Armor.AgilityPenalty);

    public ConsequenceOutcome SufferConsequence(
        ChallengeConsequence consequence, DifficultySettings settings, Dice dice)
    {
        if (consequence is ChallengeConsequence.None)
            return new ConsequenceOutcome(0, null);

        var severityDie = consequence switch
        {
            ChallengeConsequence.Minor => settings.MinorDamage,
            ChallengeConsequence.Serious => settings.SeriousDamage,
            ChallengeConsequence.Deadly => settings.DeadlyDamage,
            _ => throw new ArgumentOutOfRangeException(nameof(consequence))
        };

        var damage = dice.Roll(severityDie);
        return new ConsequenceOutcome(damage, ReceiveDamage(damage, dice));
    }

    public void Improve(AbilityKind kind, int delta)
    {
        if (delta <= 0) throw new InvalidOperationException("Improve delta must be positive.");
        ModifyAbility(kind, delta);
    }

    public void Degrade(AbilityKind kind, int delta)
    {
        if (delta >= 0) throw new InvalidOperationException("Degrade delta must be negative.");
        ModifyAbility(kind, delta);
    }

    private void ModifyAbility(AbilityKind kind, int delta)
    {
        Abilities = Abilities.ModifyAbility(kind, delta);
        if (kind == AbilityKind.Strength)
            Inventory.MaxCapacity = Inventory.CapacityFor(Abilities.Strength);
    }

    public static Character Create(Guid id, string name, int maxHp, Abilities.Abilities abilities,
        StartingEquipment equipment, Dice dice, int startingOmensCount = 0,
        CharacterClass characterClass = CharacterClass.Classless)
    {
        var items = new List<InventoryItem>();

        if (equipment.Gear1 is not null) items.Add(equipment.Gear1);

        if (equipment.Gear2 is not null) items.Add(equipment.Gear2);

        if (equipment.ClassKit is not null) items.AddRange(equipment.ClassKit);

        return new Character(
            id,
            name,
            abilities,
            equipment.Silver,
            equipment.FoodDays,
            new Inventory(equipment.Container, Inventory.CapacityFor(abilities.Strength), items),
            equipment.Weapon,
            equipment.Armor,
            equipment.Shield,
            equipment.Scrolls,
            PowerPool.Create(abilities, dice),
            maxHp,
            maxHp,
            startingOmensCount,
            characterClass);
    }
}
