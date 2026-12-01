using Moq;
using WretchedWhispers.Core.Campaigns;
using WretchedWhispers.Core.Characters;
using WretchedWhispers.Core.Characters.Classes;
using WretchedWhispers.Core.Characters.Create;
using WretchedWhispers.Core.Characters.Possessions.Scrolls;
using WretchedWhispers.Core.Characters.Possessions.Weapons;
using Xunit;

namespace WretchedWhispers.Tests.Characters.Create;

public class CharacterCreationServiceTests : TestBase
{
    private readonly Mock<ICharactersRepository> _repo = new();

    private CharacterCreationService NewService() => new(_repo.Object, Dice);

    [Fact]
    public async Task Create_SetsIdentityAndAbilitiesInRange()
    {
        var character = await NewService().Create("Hero", Difficulty.Grim);

        Assert.Equal("Hero", character.Name);
        Assert.InRange(character.Abilities.Agility.Modifier, -3, 6);
        Assert.InRange(character.Abilities.Presence.Modifier, -3, 6);
        Assert.InRange(character.Abilities.Strength.Modifier, -3, 6);
        Assert.InRange(character.Abilities.Toughness.Modifier, -3, 6);
    }

    [Fact]
    public async Task Create_ClassScroll_IsNamedForARealPower()
    {
        var character = await NewService().Create("Hero", Difficulty.Grim, CharacterClass.EsotericHermit);

        Assert.NotEmpty(character.Scrolls);
        Assert.All(character.Scrolls, s => Assert.NotNull(ScrollPowers.Find(s.Description)));
    }

    [Fact]
    public async Task Create_GearTableScroll_IsNamedForAPowerOfItsSchool()
    {
        SetupDiceRoll(12, 4); // both gear tables roll 5: the first is an unclean scroll
        SetupDiceRoll(10, 9); // the power table rolls 10

        var character = await NewService().Create("Hero", Difficulty.Grim);

        var scroll = Assert.Single(character.Scrolls);
        Assert.Equal(ScrollSchool.Unclean, scroll.School);
        Assert.Equal("Death", scroll.Description);
    }

    [Theory]
    [InlineData(0, "life elixir", ItemEffect.Heal)] // both gear tables roll 1: the second is the elixir
    [InlineData(6, "medicine chest", ItemEffect.Heal)] // both roll 7: the first is the chest
    [InlineData(10, "red poison", ItemEffect.Poison)] // both roll 11: the first is the poison
    public async Task Create_GearWithAnEffect_IsMarkedWithIt(int zeroBasedD12, string gear, ItemEffect effect)
    {
        SetupDiceRoll(12, zeroBasedD12);

        var character = await NewService().Create("Hero", Difficulty.Grim);

        Assert.All(character.Inventory.InventoryItems, item =>
            Assert.Equal(item.Description == gear ? effect : ItemEffect.None, item.Effect));
        Assert.Contains(character.Inventory.InventoryItems, item => item.Description == gear);
    }

    /// <summary>Sixth simulated run: "medicine chest (Presence + 4 uses) x4" was told as one chest, then
    /// three, then twelve uses. A thing spent a little at a time is ONE item holding its uses, and no
    /// count is written into its name.</summary>
    [Theory]
    [InlineData(2, "lantern")] // both gear tables roll 3: the first is the lantern and its oil
    [InlineData(6, "medicine chest")]
    [InlineData(10, "red poison")]
    public async Task Create_GearSpentALittleAtATime_IsOneItemHoldingItsUses(int zeroBasedD12, string gear)
    {
        SetupDiceRoll(12, zeroBasedD12);

        var character = await NewService().Create("Hero", Difficulty.Grim);

        var item = Assert.Single(character.Inventory.InventoryItems, i => i.Description == gear);
        Assert.Equal(1, item.Quantity);
        Assert.True(item.Uses > 0);
    }

    /// <summary>Seventh simulated run: every piece of starting gear was made one-time use, so picking a lock
    /// would have cost the lockpicks. Only what using uses up is spent.</summary>
    [Theory]
    [InlineData(1, "torches", true)]
    [InlineData(3, "magnesium strip", true)]
    [InlineData(4, "exquisite perfume (25s)", true)]
    [InlineData(8, "bear trap (dr14 to spot, d8 dmg)", true)] // set, and left where it was set
    [InlineData(9, "bomb (sealed bottle, d10 dmg)", true)]
    [InlineData(0, "rope 30 ft", false)]
    [InlineData(2, "small but vicious dog", false)]
    [InlineData(3, "monkeys that ignore but love you", false)]
    [InlineData(5, "sharp needle", false)]
    [InlineData(5, "toolbox", false)]
    [InlineData(6, "heavy chain 15 ft", false)]
    [InlineData(7, "metal file & lockpicks", false)]
    [InlineData(7, "grappling hook", false)]
    [InlineData(9, "crowbar (d4 dmg)", false)]
    [InlineData(11, "silver crucifix", false)]
    [InlineData(11, "tent", false)]
    public async Task Create_Gear_IsSpentByUseOnlyWhenUsingUsesItUp(int zeroBasedD12, string gear, bool spent)
    {
        SetupDiceRoll(12, zeroBasedD12); // both gear tables roll the same

        var character = await NewService().Create("Hero", Difficulty.Grim);

        var item = Assert.Single(character.Inventory.InventoryItems, i => i.Description == gear);
        Assert.Equal(spent, item.IsSpentByUse);
    }

    [Fact]
    public async Task Create_EquipsAValidWeapon()
    {
        var character = await NewService().Create("Hero", Difficulty.Grim);

        Assert.NotNull(character.Weapon);
        Assert.True(Enum.IsDefined(typeof(WeaponKind), character.Weapon.Kind));
    }

    [Fact]
    public async Task Create_HasPositiveHp_AndSaves()
    {
        var character = await NewService().Create("Hero", Difficulty.Grim);

        Assert.True(character.Hp.Current >= 1);
        Assert.True(character.Hp.Max >= 1);
        _repo.Verify(r => r.Save(It.IsAny<Character>(), It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task Create_RollsD2ForStartingOmens()
    {
        // Only d2 rolls are mocked to land on 2; ability/HP/gear dice use the mock default (roll 1),
        // whose gear results involve no d2 — so the sole d2 in creation is the omen roll.
        SetupDiceRoll(2, 1);

        var character = await NewService().Create("Hero", Difficulty.Grim);

        Assert.Equal(2, character.Omens.Count);
    }

    [Fact]
    public async Task StoryMode_AddsEightToRolledHp()
    {
        // Force every roll to its minimum so base HP is deterministic between the two characters.
        MockRandomService.Setup(r => r.GenerateRandomRoll(It.IsAny<int>())).Returns(0);

        var story = await NewService().Create("A", Difficulty.StoryMode);
        var grim = await NewService().Create("B", Difficulty.Grim);

        Assert.Equal(grim.Hp.Max + 8, story.Hp.Max);
    }
}
