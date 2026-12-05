using System.Linq;
using System.Numerics;
using Content.Server._Eclipse.NPC.Abilities;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Shared.NPC;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Eclipse.NPC;

[TestFixture]
[TestOf(typeof(NPCAbilitySystem))]
public sealed class NPCAbilityTest
{
    private const string Rock = "EclipseAbilityTestRock";

    [TestPrototypes]
    private const string Prototypes = @"
- type: npcFaction
  id: EclipseAbilityTestBlue
  hostile:
  - EclipseAbilityTestRed

- type: npcFaction
  id: EclipseAbilityTestRed
  hostile:
  - EclipseAbilityTestBlue

- type: entity
  id: EclipseAbilityTestRock
  components:
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.2
        density: 10
        mask:
        - ItemMask

- type: entity
  id: EclipseAbilityTestMobBlue
  components:
  - type: Damageable
  - type: MobState
  - type: MobThresholds
    thresholds:
      0: Alive
      100: Critical
      200: Dead
  - type: Physics
    bodyType: KinematicController
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.35
        hard: true
        layer:
        - MobLayer
        mask:
        - MobMask
  - type: NpcFactionMember
    factions:
    - EclipseAbilityTestBlue

- type: entity
  parent: EclipseAbilityTestMobBlue
  id: EclipseAbilityTestMobRed
  components:
  - type: NpcFactionMember
    factions:
    - EclipseAbilityTestRed

- type: entity
  parent: EclipseAbilityTestMobBlue
  id: EclipseAbilityTestThrower
  components:
  - type: HTN
    enabled: false
    rootTask:
      task: IdleCompound
  - type: NPCAbilities
    abilities:
    - id: TestThrow
      minRange: 3
      maxRange: 8
      initialCooldown: 0
      cooldown: 100
      charges: 1
      avoidAlliesRadius: 2
      windup: 1
      effect: !type:ThrowEntityEffect
        proto: EclipseAbilityTestRock
";

    private static async Task<int> RunScenario(float targetX, float? allyX, float seconds)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var map = await pair.CreateTestMap();

        await server.WaitPost(() =>
        {
            var origin = map.MapCoords.Position + new Vector2(0f, 10f);
            MapCoordinates At(float x) => new(origin + new Vector2(x, 0f), map.MapId);

            var thrower = entMan.SpawnEntity("EclipseAbilityTestThrower", At(0f));
            var target = entMan.SpawnEntity("EclipseAbilityTestMobRed", At(targetX));
            if (allyX is { } ax)
                entMan.SpawnEntity("EclipseAbilityTestMobBlue", At(ax));

            entMan.GetComponent<HTNComponent>(thrower).Blackboard.SetValue("Target", target);
            // HTN is off, so mark the NPC awake and in a fight by hand.
            entMan.EnsureComponent<ActiveNPCComponent>(thrower);
            entMan.EnsureComponent<NPCRangedCombatComponent>(thrower).Target = target;
        });

        await pair.RunSeconds(seconds);

        var rocks = 0;
        await server.WaitPost(() =>
        {
            rocks = entMan.EntityQuery<MetaDataComponent>()
                .Count(meta => meta.EntityPrototype?.ID == Rock);
        });

        await pair.CleanReturnAsync();
        return rocks;
    }

    [Test]
    public async Task ThrowsAfterWindupInRange()
    {
        Assert.That(await RunScenario(targetX: 5f, allyX: null, seconds: 2f), Is.EqualTo(1),
            "Target inside the range band: exactly one rock (charges: 1) after the 1 s windup.");
    }

    [Test]
    public async Task HoldsDuringWindup()
    {
        Assert.That(await RunScenario(targetX: 5f, allyX: null, seconds: 0.5f), Is.Zero,
            "Nothing should be thrown before the 1 s windup ends.");
    }

    [Test]
    public async Task SkipsTargetTooFar()
    {
        Assert.That(await RunScenario(targetX: 12f, allyX: null, seconds: 2f), Is.Zero);
    }

    [Test]
    public async Task SkipsTargetTooClose()
    {
        Assert.That(await RunScenario(targetX: 1.5f, allyX: null, seconds: 2f), Is.Zero);
    }

    [Test]
    public async Task SkipsWhenAllyNearTarget()
    {
        // Ally just behind the target.
        Assert.That(await RunScenario(targetX: 5f, allyX: 6f, seconds: 2f), Is.Zero);
    }
}
