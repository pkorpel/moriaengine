using System;
using SteamEngine.CompiledScripts;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Gameplay {
	/// <summary>
	/// #860 - Erebor's swing formulas (combat.scp), hand-worked from its integer maths.
	/// </summary>
	[Collection(EngineCollection.Name)]
	public class EreborDamageFormulaTests {
		[Theory]
		[InlineData(49, 40, 250, 1.0, 1.35, 26)] //iron longsword, armor 40: armor counts 30
		[InlineData(75, 80, 250, 1.0, 1.35, 20)] //mithril longsword, a titan
		[InlineData(49, 80, 250, 1.0, 1.35, 0)]  //armor above the attack, never a heal
		[InlineData(49, 40, 250, 1.05, 1.35, 24)] //(31500) -> koef 18, the high armor roll
		[InlineData(50, 28, 0, 1.0, 0.9, 20)]    //PvP
		public void PlayerSwing(double attack, double armor, double piercing, double roll, double damageMod, double expected) {
			Assert.Equal(expected, CombatCalculator.CalculateDamageCust(attack, armor, piercing, roll, damageMod));
		}

		[Theory]
		[InlineData(80, 65, 0, 1.0, 54)]    //titan vs full iron plate: armor takes 32.5%
		[InlineData(80, 65, 0, 0.85, 46)]   //the low random factor
		[InlineData(20, 65, 0, 1.0, 14)]
		[InlineData(80, 65, 500, 1.0, 67)]  //piercing halves the armor
		[InlineData(80, 200, 0, 1.0, 0)]    //armor 200 stops everything
		[InlineData(80, 300, 0, 1.0, 0)]    //and more doesn't heal
		public void MonsterHitsPlayer(double attack, double armor, double piercing, double random, double expected) {
			Assert.Equal(expected, CombatCalculator.CalculateDamageMvP(attack, armor, piercing, 200, random, 1.0));
		}

		[Theory]
		[InlineData(0, 0)]
		[InlineData(100, 1000)]
		[InlineData(50, 707)]
		public void SqrtIntIsAHundredTimesTheRoot(int value, int expected) {
			Assert.InRange(CombatCalculator.SqrtInt(value), expected - 1, expected + 1);
		}

		[Theory]
		[InlineData(998, 76, 2.6)]   //Dex 100, longsword: hitspeed 13
		[InlineData(998, 200, 1.0)]  //Dex 100, bare hands: 5
		[InlineData(1367, 150, 1.0)] //a titan: 5
		[InlineData(547, 150, 2.4)]  //stamina 60: 12
		[InlineData(707, 60, 4.8)]   //Mystic with 100 mana: 24
		public void SwingTakesTwoHitspeeds(int root, double weaponSpeed, double seconds) {
			Assert.Equal(seconds, CombatCalculator.CalculateSwingDelay(root, weaponSpeed, 1.0, 10).TotalSeconds, 6);
		}

		[Theory]
		[InlineData(true, false, true, 10, 100, true)]   //a tenth of a player's hit points
		[InlineData(true, false, true, 9, 100, false)]
		[InlineData(true, false, false, 5, 1000, true)]  //any monster: 5
		[InlineData(true, false, false, 4, 1000, false)]
		[InlineData(true, true, true, 500, 100, false)]  //ammo never interrupts
		[InlineData(false, false, true, 500, 100, false)] //a monster's blow doesn't either
		public void SwingInterruptsCasting(bool attackerIsPlayer, bool isRanged, bool defenderIsPlayer, int damage, int maxHits, bool expected) {
			Assert.Equal(expected, DamageManager.DoesSwingInterrupt(attackerIsPlayer, isRanged, defenderIsPlayer, damage, maxHits));
		}

		[Theory]
		[InlineData(1000, 1000, 500, 500, false, 100)] //(1000 - (1000 - 2750)/5) / 10 = 135, capped
		[InlineData(1000, 1000, 1000, 10, false, 91)]  //(1000 - (1000 - 550)/5) / 10
		[InlineData(500, 500, 0, 0, false, 40)]        //(500 - 500/5) / 10
		[InlineData(0, 0, 1000, 100, false, 20)]       //(0 + 1000/5) / 10
		[InlineData(1000, 1000, 1000, 10, true, 90)]   //an archer's stamina counts 9x: defend 545
		[InlineData(1000, 1000, 0, 0, false, 80)]
		public void HitDifficultyLimit(int skill, int tactics, int targetTactics, int targetStamina, bool shootsBack, int expected) {
			Assert.Equal(expected, CombatCalculator.CalculateHitDifficultyLimit(skill, tactics, targetTactics, targetStamina, shootsBack));
		}

		[Theory]
		[InlineData(0, 1.6)]
		[InlineData(1, 1.61)]
		[InlineData(100, 2.6)]
		[InlineData(200, 3.6)]  //the top of the bonus
		[InlineData(201, 3.6)]
		[InlineData(400, 3.6)]
		public void AttackVsMonstersGrowsWithLevelUpTo200(int level, double expected) {
			Assert.Equal(expected, DamageManager.CalculateAttackVsMonsterMultiplier(level, 1.6, 0.01, 200), 6);
		}

		[Theory]
		[InlineData(100, 18, 2.0)]  //fireball
		[InlineData(200, 18, 4.0)]
		[InlineData(300, 18, 4.0)]  //capped at 200
		[InlineData(200, 43, 2.0)]  //explosion: half
		[InlineData(200, 49, 2.0)]  //chain lightning
		[InlineData(200, 55, 2.0)]  //meteor swarm
		public void StandcastBonusGrowsWithLevelUpTo200(int level, int spellId, double expected) {
			Assert.Equal(expected, StandcastPlugin.CalculateLevelBonus(level, spellId, 0.02), 6);
		}

		[Theory]
		[InlineData(100, 20, 10, 80, 10)]
		[InlineData(100, 10, 10, 90, 10)]
		[InlineData(9, 20, 10, 8, 0)]   //whole numbers, rounded down
		public void ReactiveArmorSplitsTheBlow(int damage, int absorb, int ret, int taken, int returned) {
			ReactiveArmorPluginDef.Calculate(damage, absorb, ret, out int actualTaken, out int actualReturned);
			Assert.Equal(taken, actualTaken);
			Assert.Equal(returned, actualReturned);
		}

		[Theory]
		[InlineData(1, 3141)]
		[InlineData(30, 71280)]
		[InlineData(60, 95040)]
		public void ClassAbilityChanceGrowsWithStatsLevel(int level, int expected) {
			Assert.Equal(expected, CombatCalculator.CalculateClassAbility(level));
		}

		[Theory]
		[InlineData(100, 0, 1, 100)]
		[InlineData(100, 5, 1, 75)]   //1 - 25/100
		[InlineData(100, 9, 1, 19)]
		[InlineData(100, 5, 2, 87)]   //the cap fades half as fast
		public void BleedFadesByTheSquareOfItsTicks(double power, int ticks, int coefficient, double expected) {
			Assert.Equal(expected, BleedingEffectPluginDef.CalculateCurrentValue(power, ticks, coefficient));
		}

		[Theory]
		[InlineData(100, 5, 50, 250, 125)]   //75 left + 50
		[InlineData(240, 0, 100, 250, 250)]  //capped
		[InlineData(400, 5, 100, 250, 350)]  //a stack above the cap keeps its 87.5%
		public void BleedReapplyStacksUpToTheCap(double power, int ticks, double added, double cap, double expected) {
			Assert.Equal(expected, BleedingEffectPluginDef.CalculateReapply(power, ticks, added, cap));
		}

		[Theory]
		[InlineData(100, 0, false, 0, 1000)]   //a kryss: 10%
		[InlineData(150, 30, false, 0, 3000)]  //a cutlass, all points: 30%
		[InlineData(150, 30, true, 10, 6000)]  //and the stance doubles it
		[InlineData(50, 10, true, 0, 1000)]    //vigilant without the ability: no bonus
		public void ReboundChanceOutOfTenThousand(int weapon, int points, bool vigilant, int stance, int expected) {
			Assert.Equal(expected, ThiefDefence.CalculateReboundChance(weapon, points, vigilant, stance));
		}

		[Theory]
		[InlineData(100, 180, 65, 65, 18)]   //one piece on that part: 18% of the damage
		[InlineData(100, 180, 130, 65, 9)]   //two pieces share it
		[InlineData(100, 180, 0, 0, 0)]      //nothing worn there
		public void ArmorWearIsAShareOfTheDamage(int damage, int perDamage, int armorSum, int armor, int expected) {
			Assert.Equal(expected, CombatWear.CalculateArmorWear(damage, perDamage, armorSum, armor));
		}

		[Theory]
		[InlineData(true, 20, 50, 100, 10)]
		[InlineData(true, 20, 99, 100, 0)]   //armor: nothing for a scratch
		[InlineData(false, 20, 50, 100, 10)]
		[InlineData(false, 20, 99, 100, 1)]  //a weapon always costs at least 1
		public void RepairCostsAShareOfTheResources(bool isArmor, int count, int durability, int max, int expected) {
			Assert.Equal(expected, Repair.CalculateFirstResource(isArmor, count, durability, max));
		}

		[Fact]
		public void ZeroSpeedFallsBackToFifty() {
			Assert.Equal(2 * (0xfffff / 50) / 10.0, CombatCalculator.CalculateSwingDelay(0, 76, 1.0, 10).TotalSeconds, 6);
		}
	}
}
