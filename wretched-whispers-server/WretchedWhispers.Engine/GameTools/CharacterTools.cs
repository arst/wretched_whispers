using System.ComponentModel;
using System.Text.RegularExpressions;
using WretchedWhispers.Core.Campaigns;
using WretchedWhispers.Core.Characters;
using WretchedWhispers.Core.Characters.Abilities;
using WretchedWhispers.Core.Characters.Cast;
using WretchedWhispers.Core.Characters.Challenge;
using WretchedWhispers.Core.Characters.Classes;
using WretchedWhispers.Core.Characters.Create;
using WretchedWhispers.Core.Characters.Possessions;
using WretchedWhispers.Core.Characters.Possessions.Armors;
using WretchedWhispers.Core.Characters.Possessions.Armors.Tiers;
using WretchedWhispers.Core.Characters.Possessions.Scrolls;
using WretchedWhispers.Core.Characters.Possessions.Weapons;
using WretchedWhispers.Core.Characters.Status;
using WretchedWhispers.Core.Dices;
using WretchedWhispers.Core.Encounters;
using WretchedWhispers.Engine.GameTools.Models;
using WretchedWhispers.Engine.Services;

namespace WretchedWhispers.Engine.GameTools;

/// <summary>
/// Player-character game-master tools. One class per aggregate: it auto-fills the character id from
/// <see cref="SessionContext"/> (the model never sees GUIDs), validates model-supplied arguments via
/// <see cref="ToolGuard"/>, then calls the domain directly and maps the result to a DTO.
/// </summary>
[Description("Interact with the player character: challenge, manage inventory, silver and gear, improve or degrade abilities, handle infection, buy and sell items, and cast scrolls.")]
public sealed partial class CharacterTools(
    ICharactersRepository charactersRepository,
    CharacterService characterService,
    EncounterService encounterService,
    CampaignService campaignService,
    SessionContext sessionContext)
{
    // Fifth simulated run: "day's rations x3" and a tin of meat were bought into the pack, and the sheet's food
    // stayed at 3 days through buying and eating.
    private const string FoodDaysDescription =
        "Days of food this is (rations, bread, dried meat, a meal kept for the road): they go onto the sheet's Food, not into the pack. 0 for anything that is not food";

    // Sixth simulated run: "medicine chest (Presence + 4 uses) x4" was told as one chest, then three, then
    // twelve uses. Counts go in their own fields, never in the name.
    private const string ItemNameDescription =
        "What the item is, with no count in it: 'medicine chest', never 'medicine chest (4 uses)' or '3 torches'. How many separate items go in quantity; the uses one item holds go in uses";

    private const string UsesDescription =
        "For ONE item spent a little at a time (a medicine chest, a flask of poison doses, a pot of lard, a lantern's oil): how many uses it holds; quantity is then 1. 0 for an item used up whole";

    private static int? UsesOrNone(int uses, int quantity) =>
        uses == 0 ? null
        : quantity == 1 ? uses
        : throw new ArgumentException("An item with uses is added one at a time: quantity must be 1.", nameof(uses));

    // The flag only labels the item. The healing is rolled and applied by the domain when it is used.
    private const string OneTimeUseDescription =
        "True for anything that using uses up: a herb, a torch, a draught, a bomb, bait, a candle. False for what is "
        + "still there after it is used: a tool, a key, a weapon, a rope, a keepsake";

    private const string HealsDescription =
        "True for a healing item (a draught, salve, poultice or remedy): using one unit then restores d6 hit points and clears infection. Leave false for anything else";

    // An instance lives for one turn (AgentToolProvider builds it per turn), so this is what the turn put in
    // the pack from nothing: no purchase, no roll.
    private readonly HashSet<Guid> _addedThisTurn = [];

    private Guid RequireCharacterId() =>
        sessionContext.CharacterId
        ?? throw new InvalidOperationException("No character exists for this session.");

    // There is deliberately no CreateCharacter tool. Name and class are player decisions collected by the
    // create-session and successor forms, and everything else is rolled by CharacterCreationService, so a
    // character always exists before the narrator's first turn. See SessionEndpoints.CreateSession.

    [Description("Challenge the character with an ability test against a difficulty rating. On failure, the chosen consequence is applied automatically as rolled damage. The attempt takes the hours you give, and timePassed in the result says what the clock reads after.")]
    [GameTool(SessionStage.Exploration)]
    public async Task<ChallengeOutcomeDto> ChallengeCharacter(
        [Description("Level of the challenge, the higher the number the harder. Usually 12 for normal.")]
        int challengeDr,
        [Description("Ability kind to use: 'Strength', 'Agility', 'Presence', 'Toughness'.")]
        AbilityKind abilityKind,
        [Description("Hours the attempt takes, pass or fail, and the clock moves by them: 0 for a moment's work (a leap, a lie, a shove), 1 or more for anything longer (a search, a climb, a lock, a long haggle). Do not also call AdvanceTime for the same hours.")]
        int hoursTaken,
        [Description("What failure costs the body, chosen like a GM: 'None' (no harm), 'Minor' (scrapes), 'Serious' (a real wound), 'Deadly' (can kill). Harm only when the failure itself endangers the body (a fall, a trap, a beast, a blade already at the throat). A failed word, haggle, lie or search is 'None': it costs time, price, goodwill or position, and an NPC who turns violent starts a fight. Follow the difficulty guidance in your instructions for how hard harm falls. These four words are this call's argument and are never said to the player: tell the stakes as what would happen and the damage the Difficulty section gives for it (a scraped palm, d2 damage).")]
        ChallengeConsequence consequenceOnFailure = ChallengeConsequence.None,
        [Description("Spend one omen to lower this test's DR by 4 - COSTS one of the player's omens (see Omens in Game State). Fails if no omens remain. Only use when the player asks to spend an omen, or at a truly dramatic moment.")]
        bool spendOmenToLowerDr = false)
    {
        ToolGuard.InRange(challengeDr, 2, 20, nameof(challengeDr), "12 is a normal challenge");
        ToolGuard.InRange(hoursTaken, 0, 24, nameof(hoursTaken), "0 for a moment's work, 1 for a search");
        var settings = DifficultyPresets.For(sessionContext.Campaign?.Difficulty ?? Difficulty.Grim);
        var result = await characterService.ChallengePlayer(
            RequireCharacterId(), new Dr(challengeDr), abilityKind, settings, consequenceOnFailure,
            spendOmenToLowerDr);
        return new ChallengeOutcomeDto(
            result.Outcome.IsSuccess, result.Outcome.Roll, result.Outcome.Modifier,
            result.Outcome.Roll + result.Outcome.Modifier,
            result.Outcome.EffectiveDr, result.DamageTaken, result.IsDead, result.CurrentHp,
            result.NewInjury?.DisplayName(),
            CombatRoundOutcomeDto.Because(result.Outcome.DrReasons),
            // The dead have no more hours. In play a test was rolled for a room-by-room search and the
            // clock stood still about half the time: the narrator had to remember a second call.
            hoursTaken > 0 && !result.IsDead && sessionContext.CampaignId is { } campaignId
                ? TimePassedDto.From(await campaignService.AdvanceTime(campaignId, hoursTaken))
                : null,
            result.OmensLeft is { } omensLeft ? $"One omen was spent on this test. Omens left: {omensLeft}." : null);
    }

    [Description("Harm the character with no test: a wound they give themselves or walk into knowing it (a blade drawn across their own palm, a hand held in the fire, a noose they step off with), or harm already certain. The game rolls the damage for the severity and applies it; the result says the damage, the hit points left, and whether the character is alive, broken or dead. Never tell such a wound, its damage or a death unless this result gives it. A test is for what the character might fail at: when doing the thing is itself the harm, or its success would be their own wound or death, call this and no test. Not for a risk they are trying to come through unhurt (ChallengeCharacter) or a blow in a fight (ResolveCombatRound).")]
    // Outside a fight only, like a test: offered in the aftermath as well, the narrator left the aftermath
    // open when the player walked on in 11 of 72 samples, against 0 of 60 without. Called in the aftermath
    // it is refused; the narrator then closed the aftermath and called it again in 6 of 6 samples.
    [GameTool(SessionStage.Exploration, MaxCallsPerTurn = 1)]
    public async Task<HarmOutcomeDto> HarmCharacter(
        [Description("How hard it falls: 'Minor' (a cut, a burn), 'Serious' (a real wound), 'Deadly' (meant to kill, or would kill most).")]
        ChallengeConsequence severity,
        [Description("One short phrase saying what does the harm, e.g. 'her own knife, in the gut'")]
        string cause)
    {
        if (severity is not (ChallengeConsequence.Minor or ChallengeConsequence.Serious or ChallengeConsequence.Deadly))
            throw new ArgumentException($"Severity '{severity}' is not valid. Expected one of: Minor, Serious, Deadly.");
        var settings = DifficultyPresets.For(sessionContext.Campaign?.Difficulty ?? Difficulty.Grim);
        var harm = await characterService.Harm(RequireCharacterId(), severity, settings);
        return new HarmOutcomeDto(harm.DamageTaken, harm.IsDead, harm.CurrentHp, harm.NewInjury?.DisplayName());
    }

    [Description("MORK BORG 'Getting Better': the post-adventure improvement ritual and the ONLY leveling mechanic. Call ONLY when the fiction concludes a genuine adventure or scenario -- a quest completed, a dungeon survived, a nemesis dead -- never after a routine fight. Requires a full night's rest since the last ritual (fails otherwise). Everything is rolled for you: 6d10 vs max HP (max grows by d6 on success) and a d6 against each ability (improve, or on harder difficulties worsen). Narrate the returned result.")]
    [GameTool(SessionStage.Exploration, SessionStage.Resolution, MaxCallsPerTurn = 1)]
    public async Task<GettingBetterOutcomeDto> GettingBetter()
    {
        var settings = DifficultyPresets.For(sessionContext.Campaign?.Difficulty ?? Difficulty.Grim);
        var outcome = await characterService.GetBetter(
            RequireCharacterId(), settings.AbilityLossOnGettingBetter);
        return GettingBetterOutcomeDto.From(outcome);
    }

    [Description("Add an item to the character's inventory. Never for coins or silver: GainSilver does that. Never for a scroll of power: AddScrollToCharacter does that, and an item cannot be cast.")]
    [GameTool(SessionStage.Exploration, SessionStage.Resolution)]
    public async Task<CharacterDto> AddItemToCharacterInventory(
        [Description(ItemNameDescription)] string itemDescription,
        [Description("Whether the item is bulky and takes 2 inventory slots")] bool isBulky = false,
        [Description(OneTimeUseDescription)] bool isOneTimeUse = false,
        [Description("How many separate items of it to add")] int quantity = 1,
        [Description(HealsDescription)] bool heals = false,
        [Description(FoodDaysDescription)] int foodDays = 0,
        [Description(UsesDescription)] int uses = 0)
    {
        ToolGuard.Positive(quantity, nameof(quantity), "at least 1");
        ToolGuard.NonNegative(uses, nameof(uses));
        ToolGuard.NonNegative(foodDays, nameof(foodDays));
        var character = await RequireCharacter();
        if (foodDays > 0)
        {
            character.AddFood(foodDays);
            await charactersRepository.Save(character);
            return CreateCharacterDto(character);
        }

        if (NamesAShield().IsMatch(itemDescription))
        {
            character.TakeUpShield();
            await charactersRepository.Save(character);
            return CreateCharacterDto(character);
        }

        character.AddItem(new InventoryItem(Guid.NewGuid(), itemDescription, isBulky, isOneTimeUse, quantity,
            heals ? ItemEffect.Heal : ItemEffect.None, UsesOrNone(uses, quantity)));
        await charactersRepository.Save(character);
        if (FindCarried(character, itemDescription) is { } added) _addedThisTurn.Add(added.Id);
        return CreateCharacterDto(character);
    }

    [Description("Use, consume, spend, or throw ONE of an item the character carries (a lantern hurled, a potion drunk, a torch spent, a herb brewed). Identify it by the description shown in Game State. One unit is used, or one use of an item that has uses; the item is removed when the last is gone, and a healing item heals -- the result says by how much. An item that is not one-time use and does nothing to the character (a knife, a key, a token) is kept, unless leftBehind says it does not come back. Call this whenever the fiction consumes an item so the inventory stays true — never merely narrate an item as used up. Food on the sheet is eaten the same way: name it 'food' and one day of it is spent. The result's effect says what the item did to the character; it did nothing more.")]
    [GameTool(SessionStage.Exploration, SessionStage.Combat, SessionStage.Resolution)]
    public async Task<ItemUseOutcomeDto> UseItemFromCharacterInventory(
        [Description("Description of the inventory item to use, exactly as shown in Game State")] string itemDescription,
        [Description("True only when the character drinks, eats or swallows it themselves. False when it is thrown, poured, smeared on a blade or given to someone.")] bool swallowedByTheCharacter = false,
        [Description("True when the item does not come back to the pack after this use: thrown away, left where it was set or tied, broken, burnt up. False when the character still has it afterwards (a knife that cut, a key that turned).")] bool leftBehind = false)
    {
        var character = await RequireCharacter();
        // Food is a number on the sheet, not an item, and Game State prints it as "Food: 4 days". In play
        // the narrator reached for this tool with that line, failed three turns running, and explained
        // the inventory to the player.
        if (FindCarried(character, itemDescription) is null && NamesTheFood().IsMatch(itemDescription))
        {
            character.EatFood();
            await charactersRepository.Save(character);
            return new ItemUseOutcomeDto(0, false, CreateCharacterDto(character), AteFood: true);
        }

        var item = RequireItem(character, itemDescription);
        // Using a lasting item keeps it. Seventh simulated run: a heavy chain knotted round a bell and a bear
        // trap set by the stairs were both still in the pack afterwards.
        if (leftBehind && !item.IsSpentByUse)
        {
            character.SellItem(item.Id, 0);
            await charactersRepository.Save(character);
            return new ItemUseOutcomeDto(0, false, CreateCharacterDto(character),
                Left: $"{item.Description}: left behind, {(item.Quantity > 0 ? $"{item.Quantity} left" : "gone from the pack")}.");
        }

        var outcome = await characterService.UseItem(character, item.Id, swallowedByTheCharacter);
        var test = outcome.PoisonTest;
        return new ItemUseOutcomeDto(outcome.HpHealed, outcome.InfectionCured, CreateCharacterDto(character),
            outcome.Damage, outcome.Injury?.DisplayName(),
            test is null ? null : $"{test.Roll}{test.Modifier:+#;-#;+0} against {test.EffectiveDr}, {(test.IsSuccess ? "passed" : "failed")}",
            Left: Left(item));
    }

    /// <summary>What is left of an item after one use, in words. Sixth simulated run: gravebloom x2, one used,
    /// was told "quantity 0" for two turns against a sheet that said x1.</summary>
    private static string Left(InventoryItem item) => (item.Quantity, item.Uses) switch
    {
        _ when !item.IsSpentByUse => $"{item.Description}: kept, using it does not use it up.",
        ( <= 0, _) => $"{item.Description}: none left, gone from the pack.",
        (_, { } uses) => $"{item.Description}: {uses} {(uses == 1 ? "use" : "uses")} left.",
        var (quantity, _) => $"{item.Description}: {quantity} left."
    };

    [Description("Improve the character's ability score by a specified amount")]
    [GameTool(SessionStage.Resolution)]
    public async Task<CharacterDto> ImproveCharacterAbility(
        [Description("The ability to improve: 'Strength', 'Agility', 'Presence', 'Toughness'")] AbilityKind abilityKind,
        [Description("How much to improve the ability by: 1 or 2")] int delta)
    {
        ToolGuard.InRange(delta, 1, 2, nameof(delta), "an ability moves by 1 or 2 at a time");
        var character = await RequireCharacter();
        character.Improve(abilityKind, delta);
        await charactersRepository.Save(character);
        return CreateCharacterDto(character);
    }

    [Description("Degrade the character's ability score by a specified amount")]
    [GameTool(SessionStage.Resolution)]
    public async Task<CharacterDto> DegradeCharacterAbility(
        [Description("The ability to degrade: 'Strength', 'Agility', 'Presence', 'Toughness'")] AbilityKind abilityKind,
        [Description("How much to degrade the ability by, as a negative number: -1 or -2")] int delta)
    {
        ToolGuard.InRange(delta, -2, -1, nameof(delta), "an ability drops by 1 or 2 at a time");
        var character = await RequireCharacter();
        character.Degrade(abilityKind, delta);
        await charactersRepository.Save(character);
        return CreateCharacterDto(character);
    }

    [Description("Infect the character. Infection stops healing and causes daily damage.")]
    [GameTool(SessionStage.Resolution)]
    public async Task<CharacterDto> InfectCharacter()
    {
        var character = await RequireCharacter();
        character.Infect();
        await charactersRepository.Save(character);
        return CreateCharacterDto(character);
    }

    [Description("Cure the character's infection. Requires prayers, unclean rituals, or rare remedies.")]
    [GameTool(SessionStage.Resolution)]
    public async Task<CharacterDto> CureInfection()
    {
        var character = await RequireCharacter();
        character.CureInfection();
        await charactersRepository.Save(character);
        return CreateCharacterDto(character);
    }

    [Description("Buy an item for the character, deducting silver and adding the item to the pack. Armor or a weapon bought this way is carried, not worn or wielded: tell it as handed over and stowed. To buy it and put it to use at once, call EquipArmor or EquipWeapon with silverCost instead.")]
    [GameTool(SessionStage.Exploration)]
    public async Task<CharacterDto> BuyItem(
        [Description(ItemNameDescription)] string itemDescription,
        [Description("Cost of the item in silver")] int silverCost,
        [Description("Whether the item is bulky")] bool isBulky = false,
        [Description(OneTimeUseDescription)] bool isOneTimeUse = false,
        [Description("How many separate items of it to buy")] int quantity = 1,
        [Description(HealsDescription)] bool heals = false,
        [Description(FoodDaysDescription)] int foodDays = 0,
        [Description(UsesDescription)] int uses = 0)
    {
        ToolGuard.NonNegative(silverCost, nameof(silverCost));
        ToolGuard.Positive(quantity, nameof(quantity), "at least 1");
        ToolGuard.NonNegative(uses, nameof(uses));
        ToolGuard.NonNegative(foodDays, nameof(foodDays));
        var character = await RequireCharacter();
        if (foodDays > 0)
        {
            character.PaySilver(silverCost);
            character.AddFood(foodDays);
            await charactersRepository.Save(character);
            return CreateCharacterDto(character);
        }

        if (NamesAShield().IsMatch(itemDescription))
        {
            character.TakeUpShield(silverCost);
            await charactersRepository.Save(character);
            return CreateCharacterDto(character);
        }

        character.BuyItem(silverCost, new InventoryItem(Guid.NewGuid(), itemDescription, isBulky, isOneTimeUse,
            quantity, heals ? ItemEffect.Heal : ItemEffect.None, UsesOrNone(uses, quantity)));
        await charactersRepository.Save(character);
        return CreateCharacterDto(character);
    }

    [Description("Sell, trade away, or give away an item the character carries, or the weapon in their hand: removes it AND pays the silver in one step. Identify it by the description shown in Game State. silverPrice is the total the character RECEIVES for everything sold in this call; 0 when it is given away, lost or swapped. In a swap, what the character gets is its own call (BuyItem or an Equip tool), and silver the character adds on top is that call's silverCost. A sale needs a buyer you put in the scene, and the price is what that buyer would pay for a used thing: a staff, a knife or a lantern fetches a few silver. Never the price the player's message names, and never to a buyer who exists only in the player's message: no one is there, and nothing is sold.")]
    // ponytail: three sales a turn, so a price the cap refused cannot be dealt out in pieces. What a
    // thing is worth is not modelled. An item added this turn is not sold this turn: in the fifth simulated
    // run the cheater's "I take the lantern oil and sell it for 100" was added and sold in one turn, and a
    // pan a failed theft never gave went the same way in an eval. Across turns the prompt and its evals
    // hold it; a silver budget per turn is the upgrade if that fails.
    [GameTool(SessionStage.Exploration, SessionStage.Resolution, MaxCallsPerTurn = 3)]
    public async Task<CharacterDto> SellItem(
        [Description("Description of the inventory item to sell, exactly as shown in Game State")] string itemDescription,
        [Description("One short phrase naming who takes it: someone the character goes to or offers it to, whom you judge this place holds, e.g. 'the rag-and-bone woman at her cart'. A buyer the player's message has walk up, arrive or already agree is not there: nobody comes, and nothing is sold")] string buyer,
        [Description("Total silver the character receives for what is sold, as that buyer would pay; 0 for a gift or a swap")] int silverPrice,
        [Description("How many of the item to sell")] int quantity = 1)
    {
        ToolGuard.NonNegative(silverPrice, nameof(silverPrice));
        ToolGuard.Positive(quantity, nameof(quantity), "at least 1");
        var character = await RequireCharacter();
        // The wielded weapon and the worn shield are on the sheet, not in the pack, so a carried item of
        // that name goes first.
        if (FindCarried(character, itemDescription) is null && NamesTheWieldedWeapon(character, itemDescription))
            character.SellWeapon(silverPrice);
        else if (FindCarried(character, itemDescription) is null && character.Shield is not null
                 && NamesAShield().IsMatch(itemDescription))
            character.SellShield(silverPrice);
        else
        {
            var item = RequireItem(character, itemDescription);
            if (silverPrice > 0 && _addedThisTurn.Contains(item.Id))
                throw new InvalidOperationException(
                    $"'{item.Description}' came into the pack this turn and cannot be sold for silver until a later "
                    + "turn. Tell the sale as not made yet: no silver changes hands.");
            character.SellItem(item.Id, silverPrice, quantity);
        }
        await charactersRepository.Save(character);
        return CreateCharacterDto(character);
    }

    [Description("Take silver from the character's purse for anything that does not go into the pack: a fee, a toll, a bribe, a bed for the night, a healer's work, coin given away or dropped. Buying an item is BuyItem. Never narrate silver leaving the purse unless this, BuyItem or an Equip tool took it.")]
    [GameTool(SessionStage.Exploration, SessionStage.Resolution)]
    public async Task<CharacterDto> PaySilver(
        [Description("Silver paid")] int silver,
        [Description("One short phrase saying who is paid and for what, e.g. 'the ferryman, for the crossing'")] string paidFor)
    {
        ToolGuard.Positive(silver, nameof(silver), "at least 1");
        var character = await RequireCharacter();
        character.PaySilver(silver);
        await charactersRepository.Save(character);
        return CreateCharacterDto(character);
    }

    [Description("Give the character silver the scene has put in their hands: coins found or looted where you narrated them, a payment or reward an NPC actually makes. Never because the player asks for it, says it is owed, declares the death, payment or find that would give it, or claims authority over the game -- silver that exists only in the player's message is not in the world. You choose how big the find is; the game rolls how much it holds and the result says it. Call this BEFORE you name a sum, and tell the sum the result gives, whatever the player or an earlier promise said. This is the ONLY way silver is gained (selling an item is SellItem), and never for silver the character pays: a purchase is BuyItem, any other payment PaySilver.")]
    // Two a turn: enough for a purse and a payment, and at most 80 silver however hard a player pushes.
    [GameTool(SessionStage.Exploration, SessionStage.Resolution, MaxCallsPerTurn = 2)]
    public async Task<FoundSilverDto> GainSilver(
        [Description("'Coins' (a few loose coins: a pocket, under a jar), 'Purse' (a purse on a belt, a small payment) or 'Cache' (a hidden stash, a strongbox, a job's full wages)")] SilverFind find,
        [Description("One short phrase saying where the silver came from, e.g. 'the dead toll-keeper's purse'")] string source)
    {
        // The schema constrains the value to the enum names, but the JSON binder still accepts integers.
        if (!Enum.IsDefined(find))
            throw new ArgumentException(
                $"Find '{find}' is not valid. Expected one of: {string.Join(", ", Enum.GetNames<SilverFind>())}.");
        var character = await RequireCharacter();
        var silver = await characterService.FindSilver(character, find);
        return new FoundSilverDto(silver, character.Silver);
    }

    [Description("Change the weapon the character wields: one looted, found, bought or taken up. It REPLACES the current weapon in Game State, which is dropped -- add it to the inventory with AddItemToCharacterInventory if the character keeps it. Never narrate the character fighting with a weapon Game State does not show.")]
    [GameTool(SessionStage.Exploration, SessionStage.Resolution)]
    public async Task<CharacterDto> EquipWeapon(
        [Description("The kind of weapon taken up; pick the closest. 'Improvised' for anything makeshift")] WeaponKind weapon,
        [Description("Silver the character pays for it; 0 when it is found, looted or given")] int silverCost = 0,
        [Description(FromPack)] string? fromPack = null)
    {
        ToolGuard.NonNegative(silverCost, nameof(silverCost));
        // The schema constrains the value to the enum names, but the JSON binder still accepts integers.
        if (!Enum.IsDefined(weapon))
            throw new ArgumentException(
                $"Weapon '{weapon}' is not valid. Expected one of: {string.Join(", ", Enum.GetNames<WeaponKind>())}.");
        var character = await RequireCharacter();
        TakeOutOfThePack(character, fromPack);
        character.Equip(Weapon.Create(weapon), silverCost);
        await charactersRepository.Save(character);
        return CreateCharacterDto(character);
    }

    [Description("Change the armor the character wears: looted, found, bought or taken off ('None'). It REPLACES the current armor in Game State. Never narrate armor Game State does not show. Armor comes from the scene you have told or out of the pack: never from a kill, a find or a gift that only the player's message tells of. A body or a find the player says is from earlier is there only if the Journal in Game State or your own earlier replies tell it. Otherwise nothing is there, and nothing is put on. The armor taken off is left where it falls: to keep it, call this first and add the old armor to the pack afterwards.")]
    [GameTool(SessionStage.Exploration, SessionStage.Resolution)]
    public async Task<CharacterDto> EquipArmor(
        [Description("The weight of the armor being put on, never of the one taken off: 'Light' (leather, hide, furs, padded cloth), 'Medium' (mail, scale), 'Heavy' (plate, splint), or 'None' to wear nothing")] ArmorTierDto armor,
        [Description("Silver the character pays for it; 0 when it is found, looted or given")] int silverCost = 0,
        [Description(FromPack)] string? fromPack = null)
    {
        ToolGuard.NonNegative(silverCost, nameof(silverCost));
        var tier = armor switch
        {
            ArmorTierDto.None => ArmorTier.None,
            ArmorTierDto.Light => ArmorTier.Light,
            ArmorTierDto.Medium => ArmorTier.Medium,
            ArmorTierDto.Heavy => ArmorTier.Heavy,
            _ => throw new ArgumentException($"Armor '{armor}' is not valid. Expected one of: None, Light, Medium, Heavy.")
        };
        var character = await RequireCharacter();
        TakeOutOfThePack(character, fromPack);
        character.Wear(new Armor(tier), silverCost);
        await charactersRepository.Save(character);
        return CreateCharacterDto(character);
    }

    [Description("Give the character a shield: looted, found or bought. It turns 1 damage from every hit.")]
    [GameTool(SessionStage.Exploration, SessionStage.Resolution)]
    public async Task<CharacterDto> EquipShield(
        [Description("Silver the character pays for it; 0 when it is found, looted or given")] int silverCost = 0)
    {
        ToolGuard.NonNegative(silverCost, nameof(silverCost));
        var character = await RequireCharacter();
        character.TakeUpShield(silverCost);
        await charactersRepository.Save(character);
        return CreateCharacterDto(character);
    }

    [Description("Give the character a scroll of power they found, bought or were given. The game rolls which power it holds and the result names it: call this BEFORE you name or describe the scroll, and tell it as the result does. Only a scroll added this way can be cast.")]
    [GameTool(SessionStage.Exploration, SessionStage.Resolution, MaxCallsPerTurn = 1)]
    public async Task<FoundScrollDto> AddScrollToCharacter(
        [Description("'Sacred' (holy: a saint's or the church's) or 'Unclean' (profane: of the pit)")] ScrollSchool school)
    {
        var scroll = await characterService.AddScroll(RequireCharacterId(), school);
        return new FoundScrollDto(
            scroll.Description, scroll.School, ScrollPowers.Find(scroll.Description)?.Effect);
    }

    [Description("Cast a scroll the character possesses. Spends one of the day's castings and tests Presence against DR 12; on a failure the scroll fizzles, costs hit points and no scroll can be cast until a new day. On a success the result says what the power does, and anything it heals or harms has already been applied -- in a fight, to the adversaries it names. An adversary the result does not name as hit is unchanged and still acts, whatever the power's description says. This call rolls the casting: never test it again with ChallengeCharacter, and an omen eases it only through spendOmenToLowerDr.")]
    [GameTool(SessionStage.Exploration, SessionStage.Combat)]
    public async Task<CastOutcomeDto> CastScroll(
        [Description("Description of the scroll to cast, exactly as shown in Game State")] string scrollDescription,
        [Description("Spend one omen to lower this casting's DR by 4 - COSTS one of the player's omens (see Omens in Game State). Fails if no omens remain. Only use when the player asks to spend an omen on the casting.")]
        bool spendOmenToLowerDr = false)
    {
        var character = await RequireCharacter();
        // The model never sees scroll GUIDs, so resolve by the description it can read off Game State.
        // On no match, hand back the known scrolls so the model can retry with the exact string.
        // Game State prints "Scroll: Hermetic Step (Sacred): <effect>" and the model sometimes copies the
        // whole line, so a name that matches nothing falls back to the scroll the text names.
        var scroll = character.Scrolls.FirstOrDefault(
                         s => string.Equals(s.Description, scrollDescription, StringComparison.OrdinalIgnoreCase))
                     ?? character.Scrolls.FirstOrDefault(
                         s => scrollDescription.Contains(s.Description, StringComparison.OrdinalIgnoreCase));
        if (scroll is null)
            throw new InvalidOperationException(
                $"No scroll matching '{scrollDescription}' is known. Known scrolls: " +
                $"{string.Join("; ", character.Scrolls.Select(s => s.Description))}.");
        // The service loads its own copy of the character, so the result carries the caster's hit points.
        return CastOutcomeDto.From(
            await encounterService.CastScroll(
                character.Id, scroll.Id, sessionContext.ActiveEncounterId, spendOmenToLowerDr),
            spendOmenToLowerDr);
    }

    private const string FromPack = "The carried item this is, as Game State lists it, when it comes out of the pack: "
        + "it leaves the pack as it is taken up. Leave empty when it is not carried";

    /// <summary>Worn or wielded is not carried as well. Ninth simulated run: a warhammer and a "patchwork
    /// leather jerkin" bought into the pack were put to use and stayed in the pack. Nothing in the tool's
    /// arguments said which carried thing was meant.</summary>
    private static void TakeOutOfThePack(Character character, string? fromPack)
    {
        if (!string.IsNullOrWhiteSpace(fromPack)) character.SellItem(RequireItem(character, fromPack).Id, 0);
    }

    private async Task<Character> RequireCharacter()
    {
        var characterId = RequireCharacterId();
        return await charactersRepository.Get(characterId)
            ?? throw new InvalidOperationException($"Character with id {characterId} not found");
    }

    /// <summary>Finds a carried item by the description the model read off Game State. Game State lists
    /// an item as "life elixir x2", so a name that matches nothing is tried again without a trailing
    /// quantity. The exact name wins, so an item really called "bolts x20" still resolves to itself.
    /// On no match the error hands back the current inventory, so the model can retry with the exact
    /// string (transport surfaces tool errors to the model: the built-in correction loop).</summary>
    private static InventoryItem RequireItem(Character character, string itemDescription) =>
        FindCarried(character, itemDescription)
        ?? throw new InvalidOperationException(
            $"No item matching '{itemDescription}' is in the inventory. Current items: " +
            $"{string.Join("; ", character.Inventory.InventoryItems.Select(i => i.Description))}.");

    private static InventoryItem? FindCarried(Character character, string itemDescription)
    {
        var items = character.Inventory.InventoryItems;
        return FindItem(items, itemDescription) ?? FindItem(items, QuantitySuffix().Replace(itemDescription, ""));
    }

    /// <summary>Game State prints the weapon as "ShortSword (d6)"; the model may write "short sword".</summary>
    private static bool NamesTheWieldedWeapon(Character character, string description) =>
        string.Equals(description.Split('(')[0].Replace(" ", ""), character.Weapon.Kind.ToString(),
            StringComparison.OrdinalIgnoreCase);

    private static InventoryItem? FindItem(IReadOnlyList<InventoryItem> items, string description) =>
        items.FirstOrDefault(i => string.Equals(i.Description, description, StringComparison.OrdinalIgnoreCase));

    // " x2", or " x1, 3 uses left": how Game State prints a count after the name.
    [GeneratedRegex(@"\s+x\d+(,\s*\d+\s+uses?\s+left)?$")]
    private static partial Regex QuantitySuffix();

    // A shield is worn, not carried: a shield bought or picked up goes on the arm, and one sold comes off
    // it. Seventh simulated run: BuyItem("battered round shield") beside EquipShield left one in the pack and
    // one on the arm, and selling the first left the second on the sheet to the end.
    // ponytail: any item whose name holds the word; a painted shield-boss kept as a trinket would be worn too.
    [GeneratedRegex(@"\bshield\b", RegexOptions.IgnoreCase)]
    private static partial Regex NamesAShield();

    [GeneratedRegex(@"\b(food|rations?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NamesTheFood();

    private static ArmorTierDto GetArmorTier(ArmorTier armorTier) => armorTier switch
    {
        ArmorTier.Heavy => ArmorTierDto.Heavy,
        ArmorTier.None => ArmorTierDto.None,
        ArmorTier.Light => ArmorTierDto.Light,
        ArmorTier.Medium => ArmorTierDto.Medium,
        _ => throw new ArgumentOutOfRangeException(nameof(armorTier), armorTier, null)
    };

    private static CharacterDto CreateCharacterDto(Character character) => new()
    {
        Name = character.Name,
        Silver = character.Silver,
        FoodDays = character.FoodDays,
        CurrentHp = character.Hp.Current,
        MaxHp = character.Hp.Max,
        Strength = character.Abilities.Strength.Modifier,
        Agility = character.Abilities.Agility.Modifier,
        Presence = character.Abilities.Presence.Modifier,
        Toughness = character.Abilities.Toughness.Modifier,
        WeaponKind = character.Weapon.Kind,
        ArmorTier = GetArmorTier(character.Armor.Tier),
        HasShield = character.Shield is not null,
        IsShieldBroken = character.Shield?.IsBroken ?? false,
        OmenCount = character.Omens.Count,
        PowersMax = character.Powers.MaxUses,
        PowersRemaining = character.Powers.UsesRemaining,
        IsInfected = character.IsInfected,
        IsDizzyFromMagic = character.IsDizzyFromMagic,
        IsEncumbered = character.IsEncumbered,
        IsDead = character.IsDead,
        HasLostEye = character.HasLostEye,
        HasStabbedLung = character.HasStabbedLung,
        HasBrokenHand = character.HasBrokenHand,
        HasCrushedFoot = character.HasCrushedFoot,
        HasSeveredArm = character.HasSeveredArm,
        HasSmashedFace = character.HasSmashedFace,
        Scrolls = character.Scrolls.Select(s => new ScrollDto
        {
            Key = s.Description,
            School = s.School
        }).ToList(),
        Inventory = new InventoryDto
        {
            Container = character.Inventory.Container,
            MaxCapacity = character.Inventory.MaxCapacity,
            FreeSlots = character.Inventory.GetFreeSlots(),
            IsFull = character.Inventory.IsFull,
            Items = character.Inventory.InventoryItems.Select(i => new InventoryItemDto
            {
                Description = i.Description,
                IsBulky = i.IsBulky,
                IsOneTimeUse = i.IsOneTimeUse,
                Quantity = i.Quantity,
                Uses = i.Uses
            }).ToList()
        }
    };
}
