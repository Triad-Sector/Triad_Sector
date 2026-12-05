using System.Numerics;
using Content.Server._Eclipse.NPC.Accuracy;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Eclipse.NPC;

[TestFixture]
[TestOf(typeof(NPCAccuracySystem))]
public sealed class NPCAccuracyTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: EclipseAccuracyTestPlain

- type: entity
  id: EclipseAccuracyTestSpread
  components:
  - type: NPCAccuracy
    values:
      aimSpread: 10
      shooterMovingMultiplier: 1
      targetMovingMultiplier: 1
      smokeMultiplier: 1

- type: entity
  id: EclipseAccuracyTestMiss
  components:
  - type: NPCAccuracy
    values:
      missChance: 1
      missMin: 1
      missMax: 2
      shooterMovingMultiplier: 1
      targetMovingMultiplier: 1
      smokeMultiplier: 1

- type: entity
  id: EclipseAccuracyTestPreset
  components:
  - type: NPCAccuracy
    preset: Trained
";

    private const int Rolls = 200;

    [Test]
    public async Task AccuracyRules()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var sys = entMan.System<NPCAccuracySystem>();
            var origin = map.MapCoords.Position + new Vector2(0f, 20f);
            var coords = new MapCoordinates(origin, map.MapId);
            var target = entMan.SpawnEntity(null, new MapCoordinates(origin + new Vector2(10f, 0f), map.MapId));
            var targetPos = origin + new Vector2(10f, 0f);

            // No component: aim untouched.
            var plain = entMan.SpawnEntity("EclipseAccuracyTestPlain", coords);
            var aim = targetPos;
            Assert.That(sys.TryApplyShotError(plain, target, map.MapId, origin, targetPos, 10f, ref aim), Is.False);
            Assert.That(aim, Is.EqualTo(targetPos));

            // 10 degree cone: every shot within 5 degrees.
            var spreadShooter = entMan.SpawnEntity("EclipseAccuracyTestSpread", coords);
            var maxAngle = 0.0;
            for (var i = 0; i < Rolls; i++)
            {
                aim = targetPos;
                Assert.That(sys.TryApplyShotError(spreadShooter, target, map.MapId, origin, targetPos, 10f, ref aim), Is.True);
                var angle = Math.Abs(Angle.FromWorldVec(aim - origin).Degrees - Angle.FromWorldVec(targetPos - origin).Degrees);
                maxAngle = Math.Max(maxAngle, angle);
            }

            Assert.That(maxAngle, Is.LessThanOrEqualTo(5.0001));
            Assert.That(maxAngle, Is.GreaterThan(0.5), "200 rolls of a 10° cone should not all hit dead centre.");

            // Every shot misses 1-2 tiles to the side.
            var missShooter = entMan.SpawnEntity("EclipseAccuracyTestMiss", coords);
            for (var i = 0; i < Rolls; i++)
            {
                aim = targetPos;
                sys.TryApplyShotError(missShooter, target, map.MapId, origin, targetPos, 10f, ref aim);
                var side = Math.Abs(aim.Y - targetPos.Y);
                Assert.That(side, Is.InRange(0.999f, 2.001f));
            }

            // Preset loads at map init.
            var preset = entMan.SpawnEntity("EclipseAccuracyTestPreset", coords);
            Assert.That(entMan.GetComponent<NPCAccuracyComponent>(preset).Values.AimSpread, Is.EqualTo(6f));
            Assert.That(sys.GetLeadAccuracy(preset), Is.EqualTo(0.7f));
            Assert.That(sys.GetLeadAccuracy(plain), Is.EqualTo(1f));
        });

        await pair.CleanReturnAsync();
    }
}
