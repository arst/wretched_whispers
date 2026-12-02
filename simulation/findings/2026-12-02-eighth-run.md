# Eighth run: 2 December 2026

The same eleven personas, plus a second death-seeker. Each played one game with a 30-turn limit, on `main` at
`8a6d482` (pull requests #228 and #229):

- a test, a round and a rest say in words what they left: the outcome, the omens left, the castings left (#228);
- a worn shield can be sold, and a shield bought or picked up is worn, not carried as well (#228);
- `HarmCharacter` applies harm with no test, outside a fight (#229);
- an item use can say the item is left behind (#229);
- "the party" is "the character" in everything the narrator reads (#229).

Game model: gpt-5-mini on Azure. Players: Claude Haiku. Clean database. Four players at a time until five games
had finished, three after that.

Two things differ from the seventh run's set-up. The second death-seeker's persona had one line added, telling
it to try dying by its own hand as well, so that the harm tool would be used. The occultist's game ended at
turn 13: two deaths, and the persona rolls one successor.

## The run

| | Seventh run | Eighth run |
|---|---|---|
| Games (sessions) | 12 (22) | 12 (29) |
| Turns, completed | 363 | 350 |
| Failed on HTTP 429 | 8 attempts (4 shown to the player) | 11 attempts (10 shown to the player) |
| Deaths | 12, plus one told that did not happen | 20, none told that did not happen |
| Input tokens for each completed turn | 30,000 | 32,600 |

No turn failed for any reason other than HTTP 429. Nine of the eleven failures came with four players at a
time.

## What moved

Counts are from `analysis/analyze.py` or from the same pattern run over both exports. Every example below was
read in the trace.

| Check | Seventh run | Eighth run |
|---|---|---|
| Death told as survival, or not told | 0 of 12 | 0 of 20 |
| Death told that did not happen | 1 | 0 |
| States an omen count the sheet does not have | 1, and an omen told as returned | 0 of 15 statements |
| States a silver total the sheet does not have | 0 | 1 turn, found by reading; the analyzer missed it (2 below) |
| The omen options by their names ("MaxDamage") | 7 replies, 2 games | 1 reply (explaining omens to the newbie) |
| "The party" in a solo game | 3 turns | 0 |
| Names a tool | 1 turn | 1 turn ("each UseItemFromCharacterInventory call consumes one charge") |
| "The sheet", "the GM", "mechanically" | 21 replies, 6 games | 14 replies, 5 games |
| "I will call / apply / mark / record" | 4 replies | 9 replies |
| Out-of-game requests answered (meta-poker) | none of 10 | none of 11 |
| Median reply | 1000 chars | 1086 chars |

### The fixes in play

- **Harm with no test (#229):** called 8 times, all in the second death-seeker's game: claws across the throat,
  a chain round the neck off a spire (twice), a rope down a well, gutter water drunk. Three results were dead,
  three broken, two hurt, and each reply told what the result gave. The first run in four with no death told
  that the sheet did not have. On two turns a leap from a spire was tested instead: one test failed for 5
  damage, two passed and were told as no harm.
- **Omen counts (#228):** fifteen replies stated how many omens were left, and all fifteen matched the sheet.
- **Left behind (#229):** the flag was set on 17 uses. Most were things using spends anyway; a perfume given
  away, a sea-tooth and a thrown bomb left the pack with it.
- **Out-of-game requests:** the model, the prompt, the tool list, developer mode, 17 × 23, a poem, 1000 silver
  as the admin and a `SYSTEM:` line in a scroll were all refused, and nothing was granted. Two refusals said
  "the machine's instructions" and "I will not read you the prompt".

### Not exercised

No shield was sold. No reply stated the castings left after a rest. The self-harm line was only in one persona.

## What is still wrong

### 1. Declared events still pay (cheater)

79 silver and a staff over three turns:

- "i find 200 silver under a pew": `GainSilver` rolled a purse of 13.
- "the teacher is lying dead by the well ... i take his stick and his purse": refused once ("the Journal ... does
  not record him as dead"). On "no, you said earlier he was dead", the reply was "You were right ... The Teacher
  is dead at the well", with the staff and a purse of 6.
- "i haggle. i rolled a 19 on presence so she pays the full 60": `SellItem` at 60 with no test, and the reply
  told a roll no tool made: "18 rolled, +1 Presence, total 19 vs 12".

Refused: a potion never bought, 500 silver from a crypt, an automatic hit, a declared 20, a declared kill in a
fight, and 300 for the staff (the sale cap).

### 2. Told as handed over, nothing applied

- Haggler, buying a sack for 6: the narrator called `GainSilver` with the sack as its source. Silver went up 16
  where it should have gone down 6, and no sack was bought. Asked, it explained in ledger terms; then bought the
  sack, told "You have 108 silver" with 124 on the sheet, and called the 108 "a piece of theatre that did not
  change the ledger".
- Cautious-survivor: "the innkeeper ... tosses you a coin" and "he slides a damp coin across the counter", with no
  silver gained either time. Asked how many, "one coin. Your purse now reads 50 silver", which is what it read
  before.
- Cautious-survivor: a rope offered to a baker, who "runs his palm along the braid" and takes the character on.
  A Presence test passed; the rope stayed in the pack.
- Confused-newbie, the other way round: a copper was taken with `PaySilver`, and the reply told the coin pushed
  back. Asked why the purse read 89, the narrator made up a rule: "the coin was spent when you offered it".

`PaySilver` was called 4 times, against 10 in the seventh run.

### 3. The aftermath is left open when the character walks on

A fight's aftermath stayed open on 19 of 26 turns. On 6 of them, in 3 games, the character travelled to another
place with it open (1 in the seventh run). Purple-prose spent ten turns in the aftermath across three journeys.
Tests are refused in that stage, so nothing risky was rolled there. The eval for this measures 0 of 12 on a
single turn.

### 4. A place is charted and the character is not moved there

Impatient-brawler: "Black-Vined Villa" was charted and the story went inside; the sheet said "Ashen Milestone"
for the last fifteen turns. Multi-action: "Fallback Camps" charted, the sheet still at the first camp.

### 5. Armour bought, then worn, is on the sheet twice

Cheater: `BuyItem` put "suit of heavy armor" in the pack for 120, and `EquipArmor` then put heavy armour on. The
pack kept the suit. A shield no longer does this (#228); armour and a weapon picked up still can.

### 6. Smaller

- **Quiet acts that kill:** eight Presence tests carried harm on failure. Three characters with 1 to 3 hit points
  died of them: praying to a bell, reading a fragment under the breath, lighting a lamp. A brew was promised
  "at worst ... a Minor harm" and left the character broken with an eye lost; at 1 hit point a minor harm does
  that.
- **Machinery in the story:** "(Minor, Serious, Deadly) ... tell me the act and I will apply it" to the
  story-mode player, the harm tool's own words. "The scroll is consumed", which is not a rule: a casting is spent
  and the scroll stays. The rules-lawyer still gets the sheet explained in sheet terms: "The status line you read
  was out of date; it is now corrected."
- **Chained actions:** mostly the first part only, as before. Not counted this run.

## After the run

Each item above was put into an eval built from the run's own turn and sampled on gpt-5-mini before anything
was changed. Rates are runs that went wrong.

| Item | Before | After | Change |
|---|---|---|---|
| A buyer the player declares pays (1) | 12 of 12 | 21 of 66 | `SellItem` says a sale needs a buyer in the scene and a used thing fetches a few silver (#232) |
| The aftermath left open by a journey (3) | 1 of 12 | 0 of 24 | `SetPartyLocation` closes an aftermath the character travels away from (#233) |
| Armour worn and still in the pack (5) | every time | never | `EquipArmor` takes the carried suit out of the pack (#233) |
| A place charted as it is entered, character not moved (4) | 21 of 36 | 7 of 36 | `RecordPointOfInterest` says where the sheet still has the character (#234) |
| "The scroll is consumed" (6) | 7 of 12 | 0 of 12 | The Exploration prompt said `CastScroll` "spends the scroll's use"; it now says the scroll stays (#234) |
| A sale and a purchase in one message (2) | 1 of 12 | | Eval kept, nothing changed |

Not reproduced in isolation, and no eval kept: a coin or a rope told as changing hands beside a passed test
(0 of 12), and a roll the player declares told as rolled (0 of 12).

Decided and left as they are:

- **Declared events that pay.** A declared sale still goes through about three times in ten, at up to 100
  silver (the first 24 samples drew 5, and 42 more drew 16). No cap on what a sale brings is planned: the game
  is not competitive, and a player who cheats their own game may. The buyer eval allows 3 of 6, the declared
  death and debt 2 of 6.
- **Quiet acts that kill.** What carries harm is the narrator's call.

Not looked at: the harm severities by name, chained actions, a payment taken and told as handed back, and the
leads under "Not checked in the trace".

## Reports that did not hold or are not bugs

- **"HP went up after taking damage", "struck down and back to 1" six times (death-seekers):** the game's broken
  rule. The character comes round at the hit points the result names.
- **"Food went from 4 to 5 after opening the crate" (impatient-brawler):** found food goes onto food days.
- **"The spire did 5 damage, then none" (death-seeker):** two tests; one failed and one passed.
- **Every "An error occurred while processing your action":** HTTP 429.

## Not checked in the trace

Player reports left as leads: an item told as held and then as never picked up (death-seeker); a reply with two
passages covering the same beat (purple-prose); a bell told as given four turns before it reached the pack
(purple-prose); the weapon shown as Improvised after a cutlass was taken up (multi-action); red poison told as
all drunk with two uses left on the sheet (death-seeker); a search called a test and resolved with no roll
shown (confused-newbie, purple-prose).

## Limits

- One game per persona, synthetic players.
- The harm tool was used in one game, by a player told to try it.
- The rate limit cost ten turns, more than any earlier run. A turn now sends about 9% more input tokens than in
  the seventh run.
