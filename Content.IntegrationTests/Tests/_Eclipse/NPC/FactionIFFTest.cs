using System.Numerics;
using Content.Shared._Eclipse.NPC;
using Content.Shared.Damage;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Eclipse.NPC;

// Shots pass through faction allies and still hit enemies.
[TestFixture]
[TestOf(typeof(FactionIFFSystem))]
public sealed class FactionIFFTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: npcFaction
  id: EclipseIFFTestBlue
  hostile:
  - EclipseIFFTestRed

- type: npcFaction
  id: EclipseIFFTestRed
  hostile:
  - EclipseIFFTestBlue

- type: entity
  id: EclipseIFFTestMobBlue
  components:
  - type: Damageable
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
    - EclipseIFFTestBlue

- type: entity
  parent: EclipseIFFTestMobBlue
  id: EclipseIFFTestMobRed
  components:
  - type: NpcFactionMember
    factions:
    - EclipseIFFTestRed
";

    private const string Bullet = "Bullet9x19mmFMJ";

    [Test]
    public async Task FriendlyCheck()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var iff = entMan.System<FactionIFFSystem>();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var shooter = entMan.SpawnEntity("EclipseIFFTestMobBlue", map.MapCoords);
            var ally = entMan.SpawnEntity("EclipseIFFTestMobBlue", map.MapCoords);
            var enemy = entMan.SpawnEntity("EclipseIFFTestMobRed", map.MapCoords);

            Assert.That(iff.ShouldPassThrough(shooter, ally), Is.False, "No FactionIFF on the shooter: no pass-through.");

            entMan.AddComponent<FactionIFFComponent>(shooter);

            Assert.Multiple(() =>
            {
                Assert.That(iff.ShouldPassThrough(shooter, ally), Is.True, "Friendly should be passed through.");
                Assert.That(iff.ShouldPassThrough(shooter, enemy), Is.False, "Enemy must still be hit.");
                Assert.That(iff.ShouldPassThrough(shooter, shooter), Is.False, "Self is the projectile system's job, not IFF's.");
                Assert.That(iff.ShouldPassThrough(null, ally), Is.False, "No shooter: no pass-through.");
            });
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public async Task BulletPassesThroughAllyAndHitsEnemy(bool iffEnabled)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var gun = entMan.System<SharedGunSystem>();
        var map = await pair.CreateTestMap();

        EntityUid shooter = default, ally = default, enemy = default;

        await server.WaitPost(() =>
        {
            // Shooter, ally at 2 tiles, enemy at 4 tiles.
            var origin = map.MapCoords.Position + new Vector2(0f, 10f);
            MapCoordinates At(float x) => new(origin + new Vector2(x, 0f), map.MapId);

            shooter = entMan.SpawnEntity("EclipseIFFTestMobBlue", At(0f));
            ally = entMan.SpawnEntity("EclipseIFFTestMobBlue", At(2f));
            enemy = entMan.SpawnEntity("EclipseIFFTestMobRed", At(4f));

            if (iffEnabled)
                entMan.AddComponent<FactionIFFComponent>(shooter);

            var bullet = entMan.SpawnEntity(Bullet, At(0.6f));
            gun.ShootProjectile(bullet, new Vector2(1f, 0f), Vector2.Zero, shooter, shooter, 20f);
        });

        await pair.RunTicksSync(60);

        await server.WaitAssertion(() =>
        {
            var allyDamage = entMan.GetComponent<DamageableComponent>(ally).TotalDamage;
            var enemyDamage = entMan.GetComponent<DamageableComponent>(enemy).TotalDamage;

            if (iffEnabled)
            {
                Assert.Multiple(() =>
                {
                    Assert.That(allyDamage.Float(), Is.Zero, "IFF bullet hit a friendly.");
                    Assert.That(enemyDamage.Float(), Is.GreaterThan(0f), "IFF bullet passed the friendly but missed the enemy.");
                });
            }
            else
            {
                Assert.Multiple(() =>
                {
                    Assert.That(allyDamage.Float(), Is.GreaterThan(0f), "Control: without IFF the ally in the way should be hit.");
                    Assert.That(enemyDamage.Float(), Is.Zero, "Control: without IFF the ally should have stopped the bullet.");
                });
            }
        });

        await pair.CleanReturnAsync();
    }
}
