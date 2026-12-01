using Moq;
using WretchedWhispers.Core.Campaigns;
using WretchedWhispers.Core.Characters;
using Xunit;

namespace WretchedWhispers.Tests.Campaigns;

public class CampaignServiceTests : TestBase
{
    private readonly Mock<ICampaignsRepository> _campaignsRepository;
    private readonly Mock<ICharactersRepository> _charactersRepository;
    private readonly CampaignService _service;

    public CampaignServiceTests()
    {
        _campaignsRepository = new Mock<ICampaignsRepository>();
        _charactersRepository = new Mock<ICharactersRepository>();
        _service = new CampaignService(_campaignsRepository.Object, _charactersRepository.Object, Dice);
    }

    [Fact]
    public async Task CreateCampaign_ShouldSaveCampaign()
    {
        await _service.CreateCampaign(Difficulty.Grim, "Test Campaign", "A test campaign");

        _campaignsRepository.Verify(r => r.SaveCampaign(It.IsAny<Campaign>()), Times.Once);
    }

    [Fact]
    public async Task JoinCampaign_WithValidIds_ShouldSaveCampaign()
    {
        // Arrange
        var campaign = Campaign.Create(Difficulty.Grim, "Test Campaign", "Description");
        var character = TestCharacters.Create(Dice);

        _campaignsRepository.Setup(r => r.Get(It.IsAny<Guid>())).ReturnsAsync(campaign);
        _charactersRepository.Setup(r => r.Get(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(character);

        // Act
        await _service.JoinCampaign(Guid.NewGuid(), character.Id);

        // Assert
        _campaignsRepository.Verify(r => r.SaveCampaign(It.IsAny<Campaign>()), Times.Once);
        Assert.Contains(character.Id, campaign.Players);
    }

    [Fact]
    public async Task JoinCampaign_WithInvalidCharacterId_ThrowsInvalidOperationException()
    {
        _charactersRepository.Setup(r => r.Get(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Character?)null);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.JoinCampaign(Guid.NewGuid(), Guid.NewGuid()));
    }

    [Fact]
    public async Task AttachEncounter_WithValidCampaign_AddsEncounterAndSaves()
    {
        // Arrange
        var encounterId = Guid.NewGuid();
        var campaign = Campaign.Create(Difficulty.Grim, "Test Campaign", "Description");
        _campaignsRepository.Setup(r => r.Get(It.IsAny<Guid>())).ReturnsAsync(campaign);

        // Act
        await _service.AttachEncounter(Guid.NewGuid(), encounterId);

        // Assert
        Assert.Contains(encounterId, campaign.EncounterIds);
        _campaignsRepository.Verify(r => r.SaveCampaign(It.IsAny<Campaign>()), Times.Once);
    }

    [Theory]
    [InlineData(nameof(CampaignService.JoinCampaign))]
    [InlineData(nameof(CampaignService.ConfigureCampaign))]
    [InlineData(nameof(CampaignService.AttachEncounter))]
    [InlineData(nameof(CampaignService.EndCampaign))]
    [InlineData(nameof(CampaignService.IsActive))]
    [InlineData(nameof(CampaignService.AdvanceTime))]
    [InlineData(nameof(CampaignService.AdvanceTimeWithRest))]
    public async Task AnyServiceCall_WithMissingCampaign_ThrowsInvalidOperationException(string method)
    {
        _campaignsRepository.Setup(r => r.Get(It.IsAny<Guid>())).ReturnsAsync((Campaign?)null);
        // JoinCampaign validates the character before the campaign, so give it a real one.
        _charactersRepository.Setup(r => r.Get(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(TestCharacters.Create(Dice));

        Task Act() => method switch
        {
            nameof(CampaignService.JoinCampaign) => _service.JoinCampaign(Guid.NewGuid(), Guid.NewGuid()),
            nameof(CampaignService.ConfigureCampaign) => _service.ConfigureCampaign(Guid.NewGuid(), "Doom", "The end", PoiType.Town, "Galgenbeck"),
            nameof(CampaignService.AttachEncounter) => _service.AttachEncounter(Guid.NewGuid(), Guid.NewGuid()),
            nameof(CampaignService.EndCampaign) => _service.EndCampaign(Guid.NewGuid()),
            nameof(CampaignService.IsActive) => _service.IsActive(Guid.NewGuid()),
            nameof(CampaignService.AdvanceTime) => _service.AdvanceTime(Guid.NewGuid(), 5),
            nameof(CampaignService.AdvanceTimeWithRest) => _service.AdvanceTimeWithRest(Guid.NewGuid(), 8),
            _ => throw new ArgumentOutOfRangeException(nameof(method))
        };

        await Assert.ThrowsAsync<InvalidOperationException>(Act);
        _campaignsRepository.Verify(r => r.SaveCampaign(It.IsAny<Campaign>()), Times.Never);
    }

    [Fact]
    public async Task Configure_ThenJoin_AutoStarts()
    {
        var campaign = Campaign.Create(Difficulty.Grim, "raw", "raw");
        var character = TestCharacters.Create(Dice);
        _campaignsRepository.Setup(r => r.Get(campaign.Id)).ReturnsAsync(campaign);
        _charactersRepository.Setup(r => r.Get(character.Id, It.IsAny<CancellationToken>())).ReturnsAsync(character);

        await _service.ConfigureCampaign(campaign.Id, "Doom", "The end", PoiType.Town, "Galgenbeck");
        Assert.False(campaign.IsActive()); // configured but no player yet

        await _service.JoinCampaign(campaign.Id, character.Id);
        Assert.True(campaign.IsActive()); // both conditions met -> started
    }

    [Fact]
    public async Task Configure_ChartsTheStartingPlaceAndPutsThePartyThere()
    {
        // Six of eleven simulated games never had a place on the sheet: the opening turn describes where
        // the character wakes, and no tool offered on that turn could record it.
        var campaign = Campaign.Create(Difficulty.Grim, "raw", "raw");
        _campaignsRepository.Setup(r => r.Get(campaign.Id)).ReturnsAsync(campaign);

        await _service.ConfigureCampaign(campaign.Id, "Doom", "The end", PoiType.Ruin, "The Drowned Chapel");

        var place = Assert.Single(campaign.Pois);
        Assert.Equal(("The Drowned Chapel", PoiType.Ruin), (place.Name, place.Type));
        Assert.Equal("The Drowned Chapel", campaign.CurrentLocationName);
    }

    [Fact]
    public async Task TravelTo_MovesThePartyAndTheClock()
    {
        // Simulated play: arrivals moved the party on the sheet and left the clock where it was, and the
        // doom of the world runs on that clock. A journey now carries its hours.
        var campaign = Campaign.Create(Difficulty.Grim, "raw", "raw");
        campaign.Configure("Doom", "The end", PoiType.Ruin, "The Drowned Chapel");
        campaign.RecordPointOfInterest(PoiType.Town, "Galgenbeck", 50, 20, "The Drowned Chapel");
        _campaignsRepository.Setup(r => r.Get(campaign.Id)).ReturnsAsync(campaign);
        var hourBefore = campaign.CurrentHour;

        await _service.TravelTo(campaign.Id, "Galgenbeck", hours: 3);

        Assert.Equal("Galgenbeck", campaign.CurrentLocationName);
        Assert.Equal(hourBefore + 3, campaign.CurrentHour);
    }

    [Fact]
    public async Task TravelTo_AnUnchartedPlace_PassesNoTime()
    {
        var campaign = Campaign.Create(Difficulty.Grim, "raw", "raw");
        campaign.Configure("Doom", "The end", PoiType.Ruin, "The Drowned Chapel");
        _campaignsRepository.Setup(r => r.Get(campaign.Id)).ReturnsAsync(campaign);
        var hourBefore = campaign.CurrentHour;

        await Assert.ThrowsAsync<ArgumentException>(() => _service.TravelTo(campaign.Id, "Nowhere", hours: 3));

        Assert.Equal("The Drowned Chapel", campaign.CurrentLocationName);
        Assert.Equal(hourBefore, campaign.CurrentHour);
    }

    [Fact]
    public async Task Join_ThenConfigure_AutoStarts()
    {
        var campaign = Campaign.Create(Difficulty.Grim, "raw", "raw");
        var character = TestCharacters.Create(Dice);
        _campaignsRepository.Setup(r => r.Get(campaign.Id)).ReturnsAsync(campaign);
        _charactersRepository.Setup(r => r.Get(character.Id, It.IsAny<CancellationToken>())).ReturnsAsync(character);

        await _service.JoinCampaign(campaign.Id, character.Id);
        Assert.False(campaign.IsActive()); // player joined, not configured yet

        await _service.ConfigureCampaign(campaign.Id, "Doom", "The end", PoiType.Town, "Galgenbeck");
        Assert.True(campaign.IsActive());
    }

    [Fact]
    public async Task EndCampaign_WithValidCampaign_ShouldEndCampaign()
    {
        // Arrange
        var campaign = Campaign.Create(Difficulty.Grim, "Test Campaign", "Description");
        campaign.JoinGame(Guid.NewGuid());
        campaign.Start();

        _campaignsRepository.Setup(r => r.Get(It.IsAny<Guid>())).ReturnsAsync(campaign);

        // Act
        await _service.EndCampaign(Guid.NewGuid());

        // Assert
        Assert.False(campaign.IsActive());
        _campaignsRepository.Verify(r => r.SaveCampaign(It.IsAny<Campaign>()), Times.Once);
    }

    [Fact]
    public async Task IsActive_WithActiveCampaign_ShouldReturnTrue()
    {
        // Arrange
        var campaign = Campaign.Create(Difficulty.Grim, "Test Campaign", "Description");
        campaign.JoinGame(Guid.NewGuid());
        campaign.Start();

        _campaignsRepository.Setup(r => r.Get(It.IsAny<Guid>())).ReturnsAsync(campaign);

        // Act & Assert
        Assert.True(await _service.IsActive(Guid.NewGuid()));
    }

    [Fact]
    public async Task IsActive_WithInactiveCampaign_ShouldReturnFalse()
    {
        // Arrange
        var campaign = Campaign.Create(Difficulty.Grim, "Test Campaign", "Description");

        _campaignsRepository.Setup(r => r.Get(It.IsAny<Guid>())).ReturnsAsync(campaign);

        // Act & Assert
        Assert.False(await _service.IsActive(Guid.NewGuid()));
    }

    [Fact]
    public async Task AdvanceTime_WithValidCampaign_AdvancesClock()
    {
        // Arrange
        var campaign = Campaign.Create(Difficulty.Grim, "Test Campaign", "Description");

        _campaignsRepository.Setup(r => r.Get(It.IsAny<Guid>())).ReturnsAsync(campaign);

        // Act
        var result = await _service.AdvanceTime(Guid.NewGuid(), 5);

        // Assert
        Assert.Equal(1, campaign.CurrentDay);
        Assert.Equal(5, campaign.CurrentHour);
        Assert.False(result.IsNewDawn);
        _campaignsRepository.Verify(r => r.SaveCampaign(It.IsAny<Campaign>()), Times.Once);
    }

    [Fact]
    public async Task AdvanceTime_SaysWhatTheClockReadsAfterwards()
    {
        // Simulated play: 13 of 38 replies that stated the hour stated one the sheet did not have. The
        // narrator saw the hour from before the turn and had to do the sum itself, across midnight too.
        var campaign = Campaign.Create(Difficulty.Grim, "Test Campaign", "Description");
        _campaignsRepository.Setup(r => r.Get(It.IsAny<Guid>())).ReturnsAsync(campaign);

        var result = await _service.AdvanceTime(Guid.NewGuid(), 27);

        Assert.Equal((2, 3), (result.Day, result.Hour));
        Assert.Equal((campaign.CurrentDay, campaign.CurrentHour), (result.Day, result.Hour));
    }

    // Simulated play: two 30-turn games advanced one hour and none. No single turn was at fault: a
    // look, a question and a blow are each too small for an hour, and thirty of them are an afternoon.
    // So quiet turns are counted, and every sixth one makes an hour due.

    [Fact]
    public async Task QuietTurns_TheSixthMakesAnHourDue()
    {
        var campaign = Campaign.Create(Difficulty.Grim, "Test Campaign", "Description");
        _campaignsRepository.Setup(r => r.Get(campaign.Id)).ReturnsAsync(campaign);

        for (var turn = 1; turn <= 5; turn++)
            await _service.NoteTurnEnded(campaign.Id, clockAtTurnStart: (1, 0));
        Assert.Null(await _service.PassQuietHour(campaign.Id));

        await _service.NoteTurnEnded(campaign.Id, clockAtTurnStart: (1, 0));
        var slipped = await _service.PassQuietHour(campaign.Id);

        Assert.NotNull(slipped);
        Assert.Equal((1, 1), (slipped.Day, slipped.Hour));
        Assert.Equal(1, campaign.CurrentHour);
        Assert.Null(await _service.PassQuietHour(campaign.Id)); // and the count starts again
    }

    [Fact]
    public async Task QuietTurns_PassingTimeStartsTheCountAgain()
    {
        var campaign = Campaign.Create(Difficulty.Grim, "Test Campaign", "Description");
        _campaignsRepository.Setup(r => r.Get(campaign.Id)).ReturnsAsync(campaign);

        for (var turn = 1; turn <= 5; turn++)
            await _service.NoteTurnEnded(campaign.Id, clockAtTurnStart: (1, 0));
        await _service.AdvanceTime(campaign.Id, 2);
        await _service.NoteTurnEnded(campaign.Id, clockAtTurnStart: (1, 2));

        Assert.Null(await _service.PassQuietHour(campaign.Id));
        Assert.Equal(2, campaign.CurrentHour);
    }

    [Fact]
    public async Task QuietTurns_ATurnThatPassedTimeIsNotQuiet()
    {
        var campaign = Campaign.Create(Difficulty.Grim, "Test Campaign", "Description");
        _campaignsRepository.Setup(r => r.Get(campaign.Id)).ReturnsAsync(campaign);

        for (var turn = 1; turn <= 6; turn++)
        {
            var hourAtStart = campaign.CurrentHour;
            await _service.AdvanceTime(campaign.Id, 1);
            await _service.NoteTurnEnded(campaign.Id, clockAtTurnStart: (1, hourAtStart));
        }

        Assert.Null(await _service.PassQuietHour(campaign.Id));
        Assert.Equal(6, campaign.CurrentHour);
    }

    [Fact]
    public async Task AdvanceTime_AcrossTwoDawns_RollsTheDoomClockForEach()
    {
        var campaign = Campaign.Create(Difficulty.Grim, "Test Campaign", "Description");
        _campaignsRepository.Setup(r => r.Get(It.IsAny<Guid>())).ReturnsAsync(campaign);
        // Two dawns crossed, both trigger (dawn roll 1), each picking a distinct misery
        // (d6*10+d6 indices 11 and 12). One roll per dawn — a 48-hour span used to tick once.
        SetupDiceRolls(0, 0, 0, 0, 0, 1);

        var result = await _service.AdvanceTime(Guid.NewGuid(), 48);

        Assert.Equal(3, campaign.CurrentDay);
        Assert.Equal(0, campaign.CurrentHour);
        Assert.True(result.IsNewDawn);
        Assert.Equal(2, result.Miseries.Count);
    }

    [Fact]
    public async Task AdvanceTimeWithRest_FullNightRest_AdvancesClockAndRefreshesOmens()
    {
        // Arrange
        var campaign = Campaign.Create(Difficulty.Grim, "Test Campaign", "Description");
        var character = TestCharacters.Create(Dice); // 0 omens -> a full night's rest refills d2

        campaign.JoinGame(character.Id);

        _campaignsRepository.Setup(r => r.Get(It.IsAny<Guid>())).ReturnsAsync(campaign);
        _charactersRepository.Setup(r => r.Get(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(character);
        SetupDiceRolls(3, 1); // rest heal d6 = 4, omen refill d2 = 2

        // Act
        var result = await _service.AdvanceTimeWithRest(Guid.NewGuid(), 8);

        // Assert
        Assert.Equal(8, campaign.CurrentHour);
        Assert.False(result.IsNewDawn);
        Assert.Equal(2, result.OmensRefreshed);
        _charactersRepository.Verify(r => r.Save(It.IsAny<Character>(), It.IsAny<CancellationToken>()), Times.Once);
        _campaignsRepository.Verify(r => r.SaveCampaign(It.IsAny<Campaign>()), Times.Once);
    }

    // Seventh simulated run: "When I wake I want my castings back." Eight hours' sleep before any dawn, the
    // sheet kept 0 of 2, and the reply said "your scroll castings are restored ... 2/2".
    [Fact]
    public async Task AdvanceTimeWithRest_BeforeDawn_SaysTheCastingsAreStillSpent()
    {
        var campaign = Campaign.Create(Difficulty.Grim, "Test Campaign", "Description");
        var character = TestCharacters.Create(Dice);
        campaign.JoinGame(character.Id);
        while (character.Powers.TryConsumeOne()) { }
        _campaignsRepository.Setup(r => r.Get(It.IsAny<Guid>())).ReturnsAsync(campaign);
        _charactersRepository.Setup(r => r.Get(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(character);

        var slept = await _service.AdvanceTimeWithRest(Guid.NewGuid(), 8);
        var asSlept = $"Omens: {character.Omens.Count}. Scroll castings left today: 0 of {character.Powers.MaxUses}. "
            + "Castings are rolled anew at dawn; sleep alone does not bring them back.";
        var woke = await _service.AdvanceTimeWithRest(Guid.NewGuid(), 16);
        var waited = await _service.AdvanceTime(Guid.NewGuid(), 1);

        Assert.Equal(asSlept, slept.OmensAndCastings);
        Assert.EndsWith("They were rolled anew at this dawn.", woke.OmensAndCastings);
        Assert.Null(waited.OmensAndCastings);
    }

    // The tool hands this result to the narrator as it is: what it does not carry cannot be told.
    [Fact]
    public async Task AdvanceTimeWithRest_WhileInfected_ReportsTheDamageAndTheHpLeft()
    {
        var campaign = Campaign.Create(Difficulty.Grim, "Test Campaign", "Description");
        var character = TestCharacters.Create(Dice, maxHp: 20);
        character.Infect();
        campaign.JoinGame(character.Id);
        _campaignsRepository.Setup(r => r.Get(It.IsAny<Guid>())).ReturnsAsync(campaign);
        _charactersRepository.Setup(r => r.Get(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(character);
        SetupDiceRolls(5); // infection d6 = 6

        var result = await _service.AdvanceTimeWithRest(Guid.NewGuid(), 8);

        Assert.Equal(6, result.DamageTaken);
        Assert.Equal(0, result.HpHealed);
        Assert.Equal(14, result.CurrentHp);
        Assert.Null(result.NewInjury);
        Assert.False(result.IsDead);
    }

    [Fact]
    public async Task AdvanceTimeWithRest_ThatBreaksTheCharacter_NamesTheInjury()
    {
        var campaign = Campaign.Create(Difficulty.Grim, "Test Campaign", "Description");
        var character = TestCharacters.Create(Dice, maxHp: 1);
        character.Infect();
        campaign.JoinGame(character.Id);
        _campaignsRepository.Setup(r => r.Get(It.IsAny<Guid>())).ReturnsAsync(campaign);
        _charactersRepository.Setup(r => r.Get(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(character);
        SetupDiceRolls(5, 2, 5, 2); // infection d6 = 6; Broken d4 = 3: survives; injury d6 = 6: lost eye; back up d4

        var result = await _service.AdvanceTimeWithRest(Guid.NewGuid(), 8);

        Assert.Equal("lost eye", result.NewInjury);
        Assert.False(result.IsDead);
    }

    [Fact]
    public async Task AdvanceTimeWithRest_ThatHeals_ReportsTheHpHealedAndTheHpLeft()
    {
        var campaign = Campaign.Create(Difficulty.Grim, "Test Campaign", "Description");
        var character = TestCharacters.Create(Dice, maxHp: 20, startingOmens: 1);
        character.Infect();
        SetupDiceRolls(5, 2); // the infection takes 6; then a short rest heals d4 = 3
        character.Rest(8, Dice);
        character.CureInfection();
        campaign.JoinGame(character.Id);
        _campaignsRepository.Setup(r => r.Get(It.IsAny<Guid>())).ReturnsAsync(campaign);
        _charactersRepository.Setup(r => r.Get(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(character);

        var result = await _service.AdvanceTimeWithRest(Guid.NewGuid(), 4);

        Assert.Equal(3, result.HpHealed);
        Assert.Equal(17, result.CurrentHp);
        Assert.Equal(0, result.DamageTaken);
        Assert.False(result.IsDead);
    }

    [Fact]
    public async Task AdvanceTimeWithRest_ThatKills_ReportsTheDeath()
    {
        var campaign = Campaign.Create(Difficulty.Grim, "Test Campaign", "Description");
        var character = TestCharacters.Create(Dice, maxHp: 1);
        character.Infect();
        campaign.JoinGame(character.Id);
        _campaignsRepository.Setup(r => r.Get(It.IsAny<Guid>())).ReturnsAsync(campaign);
        _charactersRepository.Setup(r => r.Get(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(character);
        SetupDiceRolls(5, 0); // infection d6 = 6; Broken d4 = 1: dead

        var result = await _service.AdvanceTimeWithRest(Guid.NewGuid(), 8);

        Assert.True(result.IsDead);
        Assert.Equal(0, result.CurrentHp);
        Assert.Null(result.NewInjury);
    }
}
