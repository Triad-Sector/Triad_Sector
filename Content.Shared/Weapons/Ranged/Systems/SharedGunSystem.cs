using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Administration.Logs;
using Content.Shared.Audio;
using Content.Shared.Buckle.Components; // Frontier: firing when buckled in space
using Content.Shared.Camera;
using Content.Shared.CombatMode;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Examine;
using Content.Shared.Gravity;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Item;
using Content.Shared.Mech.Components; // Delta-V: Felinids in duffelbags can't shoot.
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Content.Shared.Tag;
using Content.Shared.Throwing;
using Content.Shared.Timing;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Hitscan.Components;
using Content.Shared.Weapons.Hitscan.Events;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Whitelist;
using Content.Shared._RMC14.Random;
using Content.Shared._RMC14.Weapons.Ranged.Prediction;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Robust.Shared.Spawners;
using Content.Shared.Inventory; // Mono

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem : EntitySystem
{
    [Dependency] private   ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] protected IGameTiming Timing = default!;
    [Dependency] private   INetManager _netManager = default!;
    [Dependency] protected IPrototypeManager ProtoManager = default!;
    [Dependency] protected IRobustRandom Random = default!;
    [Dependency] protected ISharedAdminLogManager Logs = default!;
    [Dependency] protected DamageableSystem Damageable = default!;
    [Dependency] protected ExamineSystemShared Examine = default!;
    [Dependency] private   ItemSlotsSystem _slots = default!;
    [Dependency] private   RechargeBasicEntityAmmoSystem _recharge = default!;
    [Dependency] protected SharedActionsSystem Actions = default!;
    [Dependency] protected SharedAppearanceSystem Appearance = default!;
    [Dependency] protected SharedAudioSystem Audio = default!;
    [Dependency] private   SharedCombatModeSystem _combatMode = default!;
    [Dependency] protected SharedContainerSystem Containers = default!;
    [Dependency] private   SharedGravitySystem _gravity = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] protected SharedPointLightSystem Lights = default!;
    [Dependency] protected SharedPopupSystem PopupSystem = default!;
    [Dependency] protected SharedPhysicsSystem Physics = default!;
    [Dependency] protected SharedProjectileSystem Projectiles = default!;
    [Dependency] protected SharedTransformSystem TransformSystem = default!;
    [Dependency] protected TagSystem TagSystem = default!;
    [Dependency] protected ThrowingSystem ThrowingSystem = default!;
    [Dependency] private   UseDelaySystem _useDelay = default!;
    [Dependency] private EntityWhitelistSystem _whitelistSystem = default!;
    [Dependency] protected SharedGunPredictionSystem? _gunPrediction = default!;
    [Dependency] private   SharedCameraRecoilSystem _recoil = default!;
    [Dependency] private   SharedMapSystem _mapSystem = default!;

    protected EntityQuery<PhysicsComponent> _physQuery; // Mono
    protected EntityQuery<ProjectileComponent> _projQuery; // Mono
    private EntityQuery<AutoShootGunComponent> _autoShootGunQuery; // Mono

    private const float InteractNextFire = 0.3f;
    private const double SafetyNextFire = 0.5;
    private const float EjectOffset = 0.4f;
    private const float DamagePitchVariation = 0.05f;
    protected const string AmmoExamineColor = "yellow";
    protected const string AmmoExamineSpecialColor = "orange"; // Mono
    protected const string FireRateExamineColor = "yellow";
    public const string ModeExamineColor = "cyan";

    private float _lastFrameTime = 0.05f;

    public override void Initialize()
    {
        SubscribeAllEvent<RequestStopShootEvent>(OnStopShootRequest);
        SubscribeLocalEvent<GunComponent, MeleeHitEvent>(OnGunMelee);

        // Ammo providers
        InitializeBallistic();
        InitializeBattery();
        InitializeCartridge();
        InitializeChamberMagazine();
        InitializeMagazine();
        InitializeRevolver();
        InitializeBasicEntity();
        InitializeClothing();
        InitializeContainer();
        InitializeSolution();
        InitializeGunExamine(); // Emberfall

        // Interactions
        SubscribeLocalEvent<GunComponent, GetVerbsEvent<AlternativeVerb>>(OnAltVerb);
        SubscribeLocalEvent<GunComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<GunComponent, CycleModeEvent>(OnCycleMode);
        SubscribeLocalEvent<GunComponent, HandSelectedEvent>(OnGunSelected);
        SubscribeLocalEvent<GunComponent, MapInitEvent>(OnMapInit);

        InitializeHolders(); // DeltaV

        _physQuery = GetEntityQuery<PhysicsComponent>(); // Mono
        _projQuery = GetEntityQuery<ProjectileComponent>(); // Mono
        _autoShootGunQuery = GetEntityQuery<AutoShootGunComponent>();
    }

    private void OnMapInit(Entity<GunComponent> gun, ref MapInitEvent args)
    {
#if DEBUG
        if (gun.Comp.NextFire > Timing.CurTime)
            Log.Warning($"Initializing a map that contains an entity that is on cooldown. Entity: {ToPrettyString(gun)}");

        DebugTools.Assert((gun.Comp.AvailableModes & gun.Comp.SelectedMode) != 0x0);
#endif

        RefreshModifiers((gun, gun));
    }

    private void OnGunMelee(EntityUid uid, GunComponent component, MeleeHitEvent args)
    {
        if (!TryComp<MeleeWeaponComponent>(uid, out var melee))
            return;

        if (melee.NextAttack > component.NextFire)
        {
            component.NextFire = melee.NextAttack;
            EntityManager.DirtyField(uid, component, nameof(GunComponent.NextFire));
        }
    }

    public List<EntityUid>? ShootRequested(
        NetEntity gun,
        NetCoordinates coordinates,
        NetEntity? target,
        List<int>? predictedProjectiles,
        ICommonSession session)
    {
        var user = session.AttachedEntity;

        if (user == null || !_combatMode.IsInCombatMode(user))
            return null;

        if (TryComp<MechPilotComponent>(user.Value, out var mechPilot))
            user = mechPilot.Mech;

        if (!TryGetGun(user.Value, out var ent, out var gunComp) ||
            HasComp<ItemComponent>(user))
            return null;

        if (ent != GetEntity(gun))
            return null;

        gunComp.ShootCoordinates = GetCoordinates(coordinates);
        // Goob edit start
        var potentialTarget = GetEntity(target);
        if (gunComp.Target == null || !gunComp.BurstActivated || !gunComp.LockOnTargetBurst)
            gunComp.Target = potentialTarget;
        // Goob edit end
        return AttemptShoot(user.Value, ent, gunComp, predictedProjectiles, session);
    }

    private void OnStopShootRequest(RequestStopShootEvent ev, EntitySessionEventArgs args)
    {
        var gunUid = GetEntity(ev.Gun);

        var user = args.SenderSession.AttachedEntity;

        if (user == null)
            return;

        if (TryComp<MechPilotComponent>(user.Value, out var mechPilot))
            user = mechPilot.Mech;

        if (!TryGetGun(user.Value, out var ent, out var gun))
            return;

        if (ent != gunUid)
            return;

        StopShooting(gunUid, gun);
    }

    public bool CanShoot(GunComponent component)
    {
        if (component.NextFire > Timing.CurTime)
            return false;

        return true;
    }

    public bool TryGetGun(EntityUid entity, out EntityUid gunEntity, [NotNullWhen(true)] out GunComponent? gunComp)
    {
        gunEntity = default;
        gunComp = null;

        if (TryComp<MechComponent>(entity, out var mech) &&
            mech.CurrentSelectedEquipment.HasValue &&
            TryComp<GunComponent>(mech.CurrentSelectedEquipment.Value, out var mechGun))
        {
            gunEntity = mech.CurrentSelectedEquipment.Value;
            gunComp = mechGun;
            return true;
        }

        if (EntityManager.TryGetComponent(entity, out HandsComponent? hands) &&
            hands.ActiveHandEntity is { } held &&
            TryComp(held, out GunComponent? gun))
        {
            gunEntity = held;
            gunComp = gun;
            return true;
        }

        // Mono edit - you can use gloves as guns now because its fucking amazing.
        if (_inventory.TryGetSlotEntity(entity, "gloves", out var gloves) &&
            TryComp<GunComponent>(gloves, out var glovesGun))
        {
            gunEntity = gloves.Value;
            gunComp = glovesGun;
            return true;
        }

        // Last resort is check if the entity itself is a gun.
        if (TryComp(entity, out gun))
        {
            gunEntity = entity;
            gunComp = gun;
            return true;
        }

        return false;
    }

    private void StopShooting(EntityUid uid, GunComponent gun)
    {
        if (gun.ShotCounter == 0)
            return;

        gun.ShotCounter = 0;
        gun.ShootCoordinates = null;
        if (!gun.LockOnTargetBurst || !gun.BurstActivated) // Goob edit
            gun.Target = null;
        Dirty(uid, gun);
    }

    /// <summary>
    /// Frontier - Sets the targeted entity of the gun. Should be called before attempting to shoot to avoid shooting over the target.
    /// </summary>
    public void SetTarget(GunComponent gun, EntityUid target)
    {
        gun.Target = target;
    }

    /// <summary>
    /// Attempts to shoot at the target coordinates. Resets the shot counter after every shot.
    /// </summary>
    public void AttemptShoot(EntityUid user, EntityUid gunUid, GunComponent gun, EntityCoordinates toCoordinates)
    {
        gun.ShootCoordinates = toCoordinates;
        AttemptShoot(user, gunUid, gun);
        gun.ShotCounter = 0;
        EntityManager.DirtyField(gunUid, gun, nameof(GunComponent.ShotCounter));
    }

    // Goobstation - Crawling turret fix
    public void AttemptShoot(EntityUid user, EntityUid gunUid, GunComponent gun, EntityCoordinates toCoordinates, EntityUid target)
    {
        gun.Target = target;
        gun.ShootCoordinates = toCoordinates;
        AttemptShoot(user, gunUid, gun);
        gun.ShotCounter = 0;
    }

    /// <summary>
    /// Shoots by assuming the gun is the user at default coordinates.
    /// </summary>
    public void AttemptShoot(EntityUid gunUid, GunComponent gun)
    {
        var coordinates = new EntityCoordinates(gunUid, gun.DefaultDirection);
        gun.ShootCoordinates = coordinates;
        AttemptShoot(gunUid, gunUid, gun);
        gun.ShotCounter = 0;
    }

    /// <summary>
    /// Mono - attempts to shoot at the target coordinates for specified duration, or refreshes duration if already shooting.
    /// </summary>
    public void AttemptShots(EntityUid user, EntityUid gunUid, GunComponent gun, EntityCoordinates toCoordinates, TimeSpan duration)
    {
        gun.ShootCoordinates = toCoordinates;
        var autoShoot = EnsureComp<AutoShootGunComponent>(gunUid);
        if (autoShoot.RemainingTime < duration)
            autoShoot.RemainingTime = duration;

        // Triad - autoshoot user
        autoShoot.User = user;
    }

    protected List<EntityUid>? AttemptShoot(EntityUid user, EntityUid gunUid, GunComponent gun, List<int>? predictedProjectiles = null, ICommonSession? userSession = null)
    {
        if (_autoShootGunQuery.TryComp(gunUid, out var auto) && !auto.CanFire && auto.RemainingTime <= TimeSpan.Zero) // Frontier // Mono
            return null; // Frontier

        if (gun.FireRateModified <= 0f ||
            !_actionBlockerSystem.CanAttack(user))
        {
            return null;
        }

        var toCoordinates = gun.ShootCoordinates;

        if (toCoordinates == null)
            return null;

        var curTime = Timing.CurTime;

        // check if anything wants to prevent shooting
        var prevention = new ShotAttemptedEvent
        {
            User = user,
            Used = (gunUid, gun)
        };
        RaiseLocalEvent(gunUid, ref prevention);
        if (prevention.Cancelled)
            return null;

        RaiseLocalEvent(user, ref prevention);
        if (prevention.Cancelled)
            return null;

        // Need to do this to play the clicking sound for empty automatic weapons
        // but not play anything for burst fire.
        if (gun.NextFire > curTime)
            return null;

        var fireRate = TimeSpan.FromSeconds(1f / gun.FireRateModified);

        if (gun.SelectedMode == SelectiveFire.Burst || gun.BurstActivated)
            fireRate = TimeSpan.FromSeconds(1f / gun.BurstFireRate);

        // Mono
        var rateMulEv = new QueryFireRateMultiplierEvent(1f);
        RaiseLocalEvent(gunUid, ref rateMulEv);
        fireRate *= rateMulEv.ReloadTimeMul;

        // First shot
        // Previously we checked shotcounter but in some cases all the bullets got dumped at once
        // curTime - fireRate is insufficient because if you time it just right you can get a 3rd shot out slightly quicker.
        if (gun.NextFire < curTime - TimeSpan.FromSeconds(0.2)) // Mono - hack to let guns properly fire faster than tickrate because shotCounter is weird
            gun.NextFire = curTime;

        var lastFire = gun.NextFire;
        var catchupTime = curTime - gun.NextFire;
        var shots = (int) Math.Max(Math.Floor(catchupTime.TotalSeconds / fireRate.TotalSeconds), 1);
        gun.NextFire += fireRate * shots;

        // NextFire has been touched regardless so need to dirty the gun.
        EntityManager.DirtyField(gunUid, gun, nameof(GunComponent.NextFire));

        // Get how many shots we're actually allowed to make, due to clip size or otherwise.
        // Don't do this in the loop so we still reset NextFire.
        if (!gun.BurstActivated)
        {
            switch (gun.SelectedMode)
            {
                case SelectiveFire.SemiAuto:
                    shots = Math.Min(shots, 1 - gun.ShotCounter);
                    break;
                case SelectiveFire.Burst:
                    shots = Math.Min(shots, gun.ShotsPerBurstModified - gun.ShotCounter);
                    break;
                case SelectiveFire.FullAuto:
                    break;
                default:
                    throw new ArgumentOutOfRangeException($"No implemented shooting behavior for {gun.SelectedMode}!");
            }
        }
        else
        {
            shots = Math.Min(shots, gun.ShotsPerBurstModified - gun.ShotCounter);
        }

        var attemptEv = new AttemptShootEvent(user, null);
        RaiseLocalEvent(gunUid, ref attemptEv);

        if (attemptEv.Cancelled)
        {
            if (attemptEv.Message != null)
            {
                PopupSystem.PopupClient(attemptEv.Message, gunUid, user);
            }
            if (!gun.LockOnTargetBurst || gun.ShootCoordinates == null) // Goobstation
                gun.Target = null;
            gun.BurstActivated = false;
            gun.BurstShotsCount = 0;
            gun.ShotCounter = 0;
            gun.NextFire = TimeSpan.FromSeconds(Math.Max(lastFire.TotalSeconds + SafetyNextFire, gun.NextFire.TotalSeconds));
            return null;
        }

        if (!Timing.IsFirstTimePredicted)
            return null;

        var fromCoordinates = Transform(user).Coordinates;
        // Remove ammo
        var ev = new TakeAmmoEvent(shots, new List<(EntityUid? Entity, IShootable Shootable)>(), fromCoordinates, user, true); // Frontier: add intent to fire

        // Listen it just makes the other code around it easier if shots == 0 to do this.
        if (shots > 0)
            RaiseLocalEvent(gunUid, ev);

        DebugTools.Assert(ev.Ammo.Count <= shots);
        DebugTools.Assert(shots >= 0);
        UpdateAmmoCount(gunUid);

        // Even if we don't actually shoot update the ShotCounter. This is to avoid spamming empty sounds
        // where the gun may be SemiAuto or Burst.
        gun.ShotCounter += shots;
        EntityManager.DirtyField(gunUid, gun, nameof(GunComponent.ShotCounter));

        if (ev.Ammo.Count <= 0)
        {
            // triggers effects on the gun if it's empty
            var emptyGunShotEvent = new OnEmptyGunShotEvent();
            RaiseLocalEvent(gunUid, ref emptyGunShotEvent);

            if (!gun.LockOnTargetBurst || gun.ShootCoordinates == null) // Goobstation
                gun.Target = null;
            gun.BurstActivated = false;
            gun.BurstShotsCount = 0;
            gun.ShotCounter = 0;
            gun.NextFire += TimeSpan.FromSeconds(gun.BurstCooldown);

            // Play empty gun sounds if relevant
            // If they're firing an existing clip then don't play anything.
            if (shots > 0)
            {
                if (ev.Reason != null && Timing.IsFirstTimePredicted)
                {
                    PopupSystem.PopupCursor(ev.Reason);
                }

                // Don't spam safety sounds at gun fire rate, play it at a reduced rate.
                // May cause prediction issues? Needs more tweaking
                gun.NextFire = TimeSpan.FromSeconds(Math.Max(lastFire.TotalSeconds + SafetyNextFire, gun.NextFire.TotalSeconds));
                Audio.PlayPredicted(gun.SoundEmpty, gunUid, user);
                return null;
            }

            return null;
        }

        // Handle burstfire
        if (gun.SelectedMode == SelectiveFire.Burst)
        {
            gun.BurstActivated = true;
        }
        if (gun.BurstActivated)
        {
            gun.BurstShotsCount += shots;
            if (gun.BurstShotsCount >= gun.ShotsPerBurstModified)
            {
                gun.NextFire += TimeSpan.FromSeconds(gun.BurstCooldown);
                if (!gun.LockOnTargetBurst || gun.ShootCoordinates == null) // Goobstation
                    gun.Target = null;
                gun.BurstActivated = false;
                gun.BurstShotsCount = 0;
                gun.ShotCounter = 0;
            }
        }

        // Shoot confirmed - sounds also played here in case it's invalid (e.g. cartridge already spent).
        var projectiles = Shoot(gunUid, gun, ev.Ammo, fromCoordinates, toCoordinates.Value, out _, user, attemptEv.ThrowItems, predictedProjectiles, userSession);
        var shotEv = new GunShotEvent(user, ev.Ammo, toCoordinates.Value); // Mono - pass coordinates
        RaiseLocalEvent(gunUid, ref shotEv);

        CauseImpulse(toCoordinates.Value, (gunUid, gun), ev.Ammo.Count);
        return projectiles;
    }

    public void Shoot(
        EntityUid gunUid,
        GunComponent gun,
        EntityUid ammo,
        EntityCoordinates fromCoordinates,
        EntityCoordinates toCoordinates,
        out bool userImpulse,
        EntityUid? user = null,
        bool throwItems = false)
    {
        var shootable = EnsureShootable(ammo);
        Shoot(gunUid, gun, new List<(EntityUid? Entity, IShootable Shootable)>(1) { (ammo, shootable) }, fromCoordinates, toCoordinates, out userImpulse, user, throwItems);
    }

    public List<EntityUid>? Shoot(
        EntityUid gunUid,
        GunComponent gun,
        List<(EntityUid? Entity, IShootable Shootable)> ammo,
        EntityCoordinates fromCoordinates,
        EntityCoordinates toCoordinates,
        out bool userImpulse,
        EntityUid? user = null,
        bool throwItems = false,
        List<int>? predictedProjectiles = null,
        ICommonSession? userSession = null)
    {
        userImpulse = true;

        if (user != null)
        {
            var selfEvent = new SelfBeforeGunShotEvent(user.Value, (gunUid, gun), ammo);
            RaiseLocalEvent(user.Value, selfEvent);
            if (selfEvent.Cancelled)
            {
                userImpulse = false;
                return null;
            }
        }

        var fromMap = TransformSystem.ToMapCoordinates(fromCoordinates);
        var toMap = TransformSystem.ToMapCoordinates(toCoordinates).Position;
        var mapDirection = toMap - fromMap.Position;
        var mapAngle = mapDirection.ToAngle();

        // If applicable, this ensures the projectile is parented to grid on spawn, instead of the map.
        var fromEnt = _mapSystem.TryFindGridAt(fromMap, out var gridUid, out _)
            ? TransformSystem.WithEntityId(fromCoordinates, gridUid)
            : TransformSystem.ToCoordinates(fromMap);

        // get gun's fromEnt-relative velocity
        var gunVelocity = Physics.GetMapLinearVelocity(gunUid) - Physics.GetMapLinearVelocity(fromEnt);

        // Seeded so the client and server roll the same spread
        var recoilRandom = new Xoroshiro64S(((long) Timing.CurTick.Value << 32) | (uint) GetNetEntity(gunUid).Id);
        // The client only predicts shots it sent a request for, so the server copy can be linked back
        var spawnProjectiles = _netManager.IsServer || (GunPrediction && userSession != null);
        var shotProjectiles = new List<EntityUid>(ammo.Count);

        var offset = -1f; // Mono
        foreach (var (ent, shootable) in ammo)
        {
            offset = offset == -1f ? 0f : offset + 1f / ammo.Count;
            // Mono - move into foreach
            var angle = GetRecoilAngle(Timing.CurTime, gun, mapDirection.ToAngle(), ref recoilRandom);
            // Update shot based on the recoil
            toMap = fromMap.Position + angle.ToVec() * mapDirection.Length();
            mapDirection = toMap - fromMap.Position;

            // pneumatic cannon doesn't shoot bullets it just throws them, ignore ammo handling
            if (throwItems && ent != null)
            {
                Recoil(user, -mapDirection, gun.CameraRecoilScalarModified);
                ShootOrThrow(ent.Value, mapDirection, gunVelocity, gun, gunUid, user, offset);
                continue;
            }

            switch (shootable)
            {
                // Cartridge shoots something else
                case CartridgeAmmoComponent cartridge:
                    if (ent == null)
                        break;

                    if (!cartridge.Spent)
                    {
                        if (spawnProjectiles)
                        {
                            var uid = Spawn(cartridge.Prototype, fromEnt);
                            CreateAndFireProjectiles(uid, cartridge, offset);

                            RaiseLocalEvent(ent.Value, new AmmoShotEvent()
                            {
                                FiredProjectiles = shotProjectiles,
                            });
                        }
                        else
                        {
                            MuzzleFlash(gunUid, cartridge, mapDirection.ToAngle(), user);
                            Audio.PlayPredicted(gun.SoundGunshotModified, gunUid, user);
                        }

                        SetCartridgeSpent(ent.Value, cartridge, true);
                        Recoil(user, -mapDirection, gun.CameraRecoilScalarModified);

                        if (cartridge.DeleteOnSpawn && (_netManager.IsServer || IsClientSide(ent.Value)))
                        {
                            Del(ent.Value);
                            break;
                        }
                    }
                    else
                    {
                        userImpulse = false;
                        Audio.PlayPredicted(gun.SoundEmpty, gunUid, user);
                    }

                    // Something like ballistic might want to leave it in the container still
                    if (_netManager.IsServer && !cartridge.DeleteOnSpawn && !Containers.IsEntityInContainer(ent.Value))
                        EjectCartridge(ent.Value, angle, false); //Mono: false: prevents shotguns from overlapping ejection sound

                    if (IsClientSide(ent.Value))
                        Del(ent.Value);
                    else
                        Dirty(ent.Value, cartridge);
                    break;
                // Ammo shoots itself
                case AmmoComponent newAmmo:
                    if (ent == null)
                        break;

                    // The client only fires ammo it spawned itself, networked rounds come from the server
                    var fired = _netManager.IsServer || (spawnProjectiles && IsClientSide(ent.Value));
                    if (fired)
                    {
                        CreateAndFireProjectiles(ent.Value, newAmmo, offset);
                    }
                    else
                    {
                        MuzzleFlash(gunUid, newAmmo, mapDirection.ToAngle(), user);
                        Audio.PlayPredicted(gun.SoundGunshotModified, gunUid, user);
                    }

                    Recoil(user, -mapDirection, gun.CameraRecoilScalarModified);

                    if (_netManager.IsClient &&
                        IsClientSide(ent.Value) &&
                        Exists(ent.Value) &&
                        (!fired || !_projQuery.HasComp(ent.Value)))
                    {
                        Del(ent.Value);
                    }
                    break;

                case HitscanAmmoComponent hitscanAmmo:
                    if (ent == null)
                        break;

                    if (_netManager.IsServer)
                    {
                        var hitscanEv = new HitscanTraceEvent
                        {
                            FromCoordinates = fromCoordinates,
                            ShotDirection = mapDirection.Normalized(),
                            Gun = gunUid,
                            Shooter = user,
                            Target = gun.Target,
                        };
                        RaiseLocalEvent(ent.Value, ref hitscanEv);
                        Spawn(hitscanAmmo.CasingPrototype, fromEnt); // Mono
                    }

                    Audio.PlayPredicted(gun.SoundGunshotModified, gunUid, user);
                    Recoil(user, -mapDirection, gun.CameraRecoilScalarModified);

                    if (_netManager.IsServer || IsClientSide(ent.Value))
                        Del(ent.Value);
                    break;

                default:
                    throw new ArgumentOutOfRangeException();
            }
        }

        RaiseLocalEvent(gunUid, new AmmoShotEvent()
        {
            FiredProjectiles = shotProjectiles,
        });

        return shotProjectiles;

        void CreateAndFireProjectiles(EntityUid ammoEnt, AmmoComponent ammoComp, float offset = 0f)
        {
            if (TryComp<ProjectileSpreadComponent>(ammoEnt, out var ammoSpreadComp))
            {
                var spreadEvent = new GunGetAmmoSpreadEvent(ammoSpreadComp.Spread);
                RaiseLocalEvent(gunUid, ref spreadEvent);

                var angles = LinearSpread(mapAngle - spreadEvent.Spread / 2,
                    mapAngle + spreadEvent.Spread / 2, ammoSpreadComp.Count);

                FireProjectile(ammoEnt, angles[0].ToVec(), offset);

                for (var i = 1; i < ammoSpreadComp.Count; i++)
                {
                    var newuid = Spawn(ammoSpreadComp.Proto, fromEnt);
                    FireProjectile(newuid, angles[i].ToVec(), offset);
                }
            }
            else
            {
                FireProjectile(ammoEnt, mapDirection, offset);
            }

            MuzzleFlash(gunUid, ammoComp, mapDirection.ToAngle(), user);
            Audio.PlayPredicted(gun.SoundGunshotModified, gunUid, user);
        }

        void FireProjectile(EntityUid projectile, Vector2 direction, float offset)
        {
            var index = shotProjectiles.Count;
            ShootOrThrow(projectile, direction, gunVelocity, gun, gunUid, user, offset);
            shotProjectiles.Add(projectile);
            MarkPredicted(projectile, index);
        }

        // Links the server projectile to the client's predicted copy, both sides fire in the same order
        void MarkPredicted(EntityUid projectile, int index)
        {
            if (!_netManager.IsServer ||
                !GunPrediction ||
                predictedProjectiles == null ||
                userSession == null ||
                index >= predictedProjectiles.Count ||
                !_projQuery.HasComp(projectile) ||
                HasComp<PredictedProjectileServerComponent>(projectile))
            {
                return;
            }

            var comp = new PredictedProjectileServerComponent
            {
                Shooter = userSession,
                ClientId = predictedProjectiles[index],
                ClientEnt = userSession.AttachedEntity,
            };
            AddComp(projectile, comp, true);
            Dirty(projectile, comp);
        }
    }

    private void ShootOrThrow(EntityUid uid, Vector2 mapDirection, Vector2 gunVelocity, GunComponent gun, EntityUid gunUid, EntityUid? user,
                              float offset = 0f) // Mono - add offset
    {
        if (gun.Target is { } target && !TerminatingOrDeleted(target))
        {
            var targeted = EnsureComp<TargetedProjectileComponent>(uid);
            targeted.Target = target;
            Dirty(uid, targeted);
        }

        // Do a throw
        if (!_projQuery.TryComp(uid, out var projectileComp))
        {
            if (_netManager.IsServer || IsClientSide(uid))
                RemoveShootable(uid);

            if (Containers.TryGetContainingContainer(uid, out var container))
                Containers.Remove(uid, container);

            // TODO: Someone can probably yeet this a billion miles so need to pre-validate input somewhere up the call stack.
            ThrowingSystem.TryThrow(uid, mapDirection, gun.ProjectileSpeedModified, user);
            return;
        }

        projectileComp.Damage *= gun.DamageModifier;
        ShootProjectile(uid, mapDirection, gunVelocity, gunUid, user, gun.ProjectileSpeedModified, offset); // Mono - add offset
        OnProjectileFired(uid, gunUid);
    }

    protected virtual void OnProjectileFired(EntityUid projectile, EntityUid gunUid)
    {
    }

    /// <summary>
    /// Gets a linear spread of angles between start and end.
    /// </summary>
    /// <param name="start">Start angle in degrees</param>
    /// <param name="end">End angle in degrees</param>
    /// <param name="intervals">How many shots there are</param>
    private Angle[] LinearSpread(Angle start, Angle end, int intervals)
    {
        var angles = new Angle[intervals];
        DebugTools.Assert(intervals > 1);

        for (var i = 0; i <= intervals - 1; i++)
        {
            angles[i] = new Angle(start + (end - start) * i / (intervals - 1));
        }

        return angles;
    }

    private Angle GetRecoilAngle(TimeSpan curTime, GunComponent component, Angle direction, ref Xoroshiro64S random)
    {
        var timeSinceLastFire = (curTime - component.LastFire).TotalSeconds;
        var newTheta = MathHelper.Clamp(component.CurrentAngle.Theta + component.AngleIncreaseModified.Theta - component.AngleDecayModified.Theta * timeSinceLastFire, component.MinAngleModified.Theta, component.MaxAngleModified.Theta);
        component.CurrentAngle = new Angle(newTheta);
        component.LastFire = component.NextFire;

        // Convert it so angle can go either side.
        var roll = random.NextFloat(-0.5f, 0.5f);
        var spread = component.CurrentAngle.Theta * roll;
        var angle = new Angle(direction.Theta + spread);
        DebugTools.Assert(spread <= component.MaxAngleModified.Theta);
        return angle;
    }

    private void Recoil(EntityUid? user, Vector2 recoil, float recoilScalar)
    {
        if (!_netManager.IsClient || !Timing.IsFirstTimePredicted || user == null || recoil == Vector2.Zero || recoilScalar == 0)
            return;

        _recoil.KickCamera(user.Value, recoil.Normalized() * 0.5f * recoilScalar);
    }

    public virtual void ShootProjectile(EntityUid uid, Vector2 direction, Vector2 gunVelocity, EntityUid gunUid, EntityUid? user = null, float speed = 20f,
                                        float offset = 0f) // Mono - add offset
    {
        var physics = _physQuery.CompOrNull(uid) ?? EnsureComp<PhysicsComponent>(uid);
        Physics.SetBodyStatus(uid, physics, BodyStatus.InAir);

        var targetVelocity = gunVelocity + direction.Normalized() * speed;
        Physics.SetLinearVelocity(uid, targetVelocity, body: physics);
        // Mono
        if (offset != 0f)
        {
            var bulletXform = Transform(uid);
            var offsetVec = targetVelocity * offset * _lastFrameTime;
            offsetVec = (-TransformSystem.GetWorldRotation(bulletXform.ParentUid)).RotateVec(offsetVec);
            TransformSystem.SetCoordinates(uid, bulletXform.Coordinates.Offset(offsetVec));
        }

        var projectile = _projQuery.CompOrNull(uid) ?? EnsureComp<ProjectileComponent>(uid);
        Projectiles.SetShooter(uid, projectile, user ?? gunUid);
        projectile.Weapon = gunUid;

        TransformSystem.SetWorldRotation(uid, direction.ToWorldAngle() + projectile.Angle);
    }

    // Mono
    public bool TryNextShootPrototype(Entity<GunComponent?> gun, [NotNullWhen(true)] out EntityPrototype? proto)
    {
        proto = null;
        if (!Resolve(gun, ref gun.Comp))
            return false;

        var checkEv = new CheckShootPrototypeEvent();
        RaiseLocalEvent(gun, ref checkEv);
        proto = checkEv.ShootPrototype;

        return proto != null;
    }

    // Mono
    public EntityPrototype GetBulletPrototype(EntityPrototype cartridge)
    {
        if (cartridge.TryComp<CartridgeAmmoComponent>(out var cartComp, Factory))
        {
            return ProtoManager.Index(cartComp.Prototype);
        }
        return cartridge;
    }

    // Mono
    public DamageSpecifier GetNextDamage(Entity<GunComponent?> gun)
    {
        if (!TryNextShootPrototype(gun, out var shoot))
            return new();

        return GetBulletDamage(shoot);
    }

    // Mono
    public DamageSpecifier GetBulletDamage(EntityPrototype bullet)
    {
        var shoot = GetBulletPrototype(bullet);
        if (shoot.TryComp<HitscanBasicDamageComponent>(out var hitscan, Factory))
            return hitscan.Damage;
        if (shoot.TryComp<ProjectileComponent>(out var proj, Factory))
            return proj.Damage;
        return new();
    }

    // Mono - used for multiple-per-frame projectile offset
    public override void Update(float frameTime)
    {
        _lastFrameTime = frameTime;

        // Triad: a projectile routinely outlives the thing it was aimed at, most often because a grid
        // cleanup deletes the target ship while rounds are still in the air. The dead uid stays in the
        // networked Target field, so PvsSystem's serializer logs a resolve error carrying a full stack
        // trace on every state send, per player, for the rest of the projectile's life. The component
        // only ever answers "is this projectile aimed at me", which a deleted target can never satisfy,
        // so drop it. Server only: on the client an out-of-PVS target legitimately reads as deleted, and
        // removing it there would just fight the next state.
        if (_netManager.IsServer)
        {
            var targetedQuery = EntityQueryEnumerator<TargetedProjectileComponent>();
            while (targetedQuery.MoveNext(out var uid, out var targeted))
            {
                if (!TerminatingOrDeleted(targeted.Target))
                    continue;

                RemCompDeferred<TargetedProjectileComponent>(uid);
            }
        }
    }

    protected abstract void Popup(string message, EntityUid? uid, EntityUid? user);

    /// <summary>
    /// Call this whenever the ammo count for a gun changes.
    /// </summary>
    protected virtual void UpdateAmmoCount(EntityUid uid, bool prediction = true) {}

    protected void SetCartridgeSpent(EntityUid uid, CartridgeAmmoComponent cartridge, bool spent)
    {
        if (cartridge.Spent != spent)
            DirtyField(uid, cartridge, nameof(CartridgeAmmoComponent.Spent));

        cartridge.Spent = spent;

        if (cartridge.DeleteOnSpawn) // Mono - No need to update appearance if cartridge is getting deleted anyways
            return;

        if (cartridge.AutoTimedDespawn != 0)
            EnsureComp<TimedDespawnComponent>(uid).Lifetime = cartridge.AutoTimedDespawn;
        // End mono

        Appearance.SetData(uid, AmmoVisuals.Spent, spent);
    }

    /// <summary>
    /// Drops a single cartridge / shell
    /// </summary>
    protected void EjectCartridge(
        EntityUid entity,
        Angle? angle = null,
        bool playSound = true)
    {
        // TODO: Sound limit version.
        var offsetPos = Random.NextVector2(EjectOffset);
        var xform = Transform(entity);

        var coordinates = xform.Coordinates;
        coordinates = coordinates.Offset(offsetPos);

        TransformSystem.SetLocalRotation(xform, Random.NextAngle());
        TransformSystem.SetCoordinates(entity, xform, coordinates);

        // decides direction the casing ejects and only when not cycling
        if (angle != null)
        {
            Angle ejectAngle = angle.Value;
            ejectAngle += 3.7f; // 212 degrees; casings should eject slightly to the right and behind of a gun
            ThrowingSystem.TryThrow(entity, ejectAngle.ToVec().Normalized() / 100, 5f);
        }
        if (playSound && TryComp<CartridgeAmmoComponent>(entity, out var cartridge))
        {
            Audio.PlayPvs(cartridge.EjectSound, entity, AudioParams.Default.WithVariation(SharedContentAudioSystem.DefaultVariation).WithVolume(-1f));
        }
    }

    protected IShootable EnsureShootable(EntityUid uid)
    {
        if (TryComp<CartridgeAmmoComponent>(uid, out var cartridge))
            return cartridge;

        if (TryComp<HitscanAmmoComponent>(uid, out var hitscanAmmo))
            return hitscanAmmo;

        return EnsureComp<AmmoComponent>(uid);
    }

    protected void RemoveShootable(EntityUid uid)
    {
        RemCompDeferred<CartridgeAmmoComponent>(uid);
        RemCompDeferred<AmmoComponent>(uid);
    }

    protected void MuzzleFlash(EntityUid gun, AmmoComponent component, Angle worldAngle, EntityUid? user = null)
    {
        var attemptEv = new GunMuzzleFlashAttemptEvent();
        RaiseLocalEvent(gun, ref attemptEv);
        if (attemptEv.Cancelled)
            return;

        var sprite = component.MuzzleFlash;

        if (sprite == null)
            return;

        var ev = new MuzzleFlashEvent(GetNetEntity(gun), sprite, worldAngle, component.MuzzleLightColor.ToHex(), component.MuzzleLightRadius, component.MuzzleLightEnergy); // Triad
        CreateEffect(gun, ev, user);
    }

    // Mono - rewritten
    public void CauseImpulse(EntityCoordinates toCoordinates, Entity<GunComponent> ent, float scale)
    {
        var totalImpulse = ent.Comp.Recoil * scale;
        var selfXform = Transform(ent);

        var impulseCoord = new EntityCoordinates(ent, Vector2.Zero);

        if (Containers.TryGetContainingContainer(ent.Owner, out var container))
            impulseCoord = TransformSystem.WithEntityId(impulseCoord, container.Owner);
        else if (selfXform.Anchored && selfXform.ParentUid != selfXform.MapUid)
            impulseCoord = TransformSystem.WithEntityId(impulseCoord, selfXform.ParentUid);

        var toEnt = impulseCoord.EntityId;
        if (!_physQuery.TryComp(toEnt, out var toBody))
            return;

        // velocity is in world-aligned coordinates so get vec based off that
        var worldSource = TransformSystem.GetWorldPosition(toEnt);
        var worldTarget = TransformSystem.ToWorldPosition(toCoordinates);
        var dirVec = worldTarget - worldSource;
        dirVec.Normalize();

        var pos = impulseCoord.Position;
        pos = (pos - toBody.LocalCenter) * ent.Comp.RecoilRotation + toBody.LocalCenter;
        Physics.ApplyLinearImpulse(toEnt, -dirVec * totalImpulse, pos);
    }

    public void RefreshModifiers(Entity<GunComponent?> gun, EntityUid? User = null) // GoobStation change - User for NoWieldNeeded
    {
        if (!Resolve(gun, ref gun.Comp))
            return;

        var comp = gun.Comp;
        var ev = new GunRefreshModifiersEvent(
            (gun, comp),
            comp.SoundGunshot,
            comp.CameraRecoilScalar,
            comp.AngleIncrease,
            comp.AngleDecay,
            comp.MaxAngle,
            comp.MinAngle,
            comp.ShotsPerBurst,
            comp.FireRate,
            comp.ProjectileSpeed,
            User // GoobStation change - User for NoWieldNeeded
        );

        // Begin DeltaV additions
        // Raise an event at the user of the gun so they have a chance to modify the gun's details.
        if (gun.Comp.Holder != null)
        {
            RaiseLocalEvent(gun.Comp.Holder.Value, ref ev);
        }
        // End DeltaV additions

        RaiseLocalEvent(gun, ref ev);

        if (comp.SoundGunshotModified != ev.SoundGunshot)
        {
            comp.SoundGunshotModified = ev.SoundGunshot;
            DirtyField(gun, nameof(GunComponent.SoundGunshotModified));
        }

        if (!MathHelper.CloseTo(comp.CameraRecoilScalarModified, ev.CameraRecoilScalar))
        {
            comp.CameraRecoilScalarModified = ev.CameraRecoilScalar;
            DirtyField(gun, nameof(GunComponent.CameraRecoilScalarModified));
        }

        if (!comp.AngleIncreaseModified.EqualsApprox(ev.AngleIncrease))
        {
            comp.AngleIncreaseModified = ev.AngleIncrease;
            DirtyField(gun, nameof(GunComponent.AngleIncreaseModified));
        }

        if (!comp.AngleDecayModified.EqualsApprox(ev.AngleDecay))
        {
            comp.AngleDecayModified = ev.AngleDecay;
            DirtyField(gun, nameof(GunComponent.AngleDecayModified));
        }

        if (!comp.MaxAngleModified.EqualsApprox(ev.MaxAngle))
        {
            comp.MaxAngleModified = ev.MaxAngle;
            DirtyField(gun, nameof(GunComponent.MaxAngleModified));
        }

        if (!comp.MinAngleModified.EqualsApprox(ev.MinAngle))
        {
            comp.MinAngleModified = ev.MinAngle;
            DirtyField(gun, nameof(GunComponent.MinAngleModified));
        }

        if (comp.ShotsPerBurstModified != ev.ShotsPerBurst)
        {
            comp.ShotsPerBurstModified = ev.ShotsPerBurst;
            DirtyField(gun, nameof(GunComponent.ShotsPerBurstModified));
        }

        if (!MathHelper.CloseTo(comp.FireRateModified, ev.FireRate))
        {
            comp.FireRateModified = ev.FireRate;
            DirtyField(gun, nameof(GunComponent.FireRateModified));
        }

        if (!MathHelper.CloseTo(comp.ProjectileSpeedModified, ev.ProjectileSpeed))
        {
            comp.ProjectileSpeedModified = ev.ProjectileSpeed;
            DirtyField(gun, nameof(GunComponent.ProjectileSpeedModified));
        }
    }

    public void SetFireRate(GunComponent component, float fireRate) // Goobstation
    {
        component.FireRate = fireRate;
    }

    public void SetUseKey(GunComponent component, bool useKey) // Goobstation
    {
        component.UseKey = useKey;
    }

    public void SetSoundGunshot(GunComponent component, SoundSpecifier? sound) // Goobstation
    {
        component.SoundGunshot = sound;
    }

    protected abstract void CreateEffect(EntityUid gunUid, MuzzleFlashEvent message, EntityUid? user = null);

    public bool GunPrediction => _gunPrediction?.GunPrediction ?? false;

    public void PlayImpactSound(EntityUid otherEntity, DamageSpecifier? modifiedDamage, SoundSpecifier? weaponSound, bool forceWeaponSound, Robust.Shared.Player.Filter? filter = null, Entity<ProjectileComponent, PhysicsComponent>? projectile = null)
    {
        DebugTools.Assert(!Deleted(otherEntity), "Impact sound entity was deleted");

        // The client only plays hits from its own predicted projectiles, the server sends everything else
        if (_netManager.IsClient)
        {
            if (projectile is not { } proj || !IsClientSide(proj.Owner))
                return;

            filter = Robust.Shared.Player.Filter.Local();
        }

        filter ??= Robust.Shared.Player.Filter.Pvs(otherEntity, entityManager: EntityManager);
        if (filter.Count == 0)
            return;

        // Like projectiles and melee,
        // 1. Entity specific sound
        // 2. Ammo's sound
        // 3. Nothing
        if (!forceWeaponSound && modifiedDamage != null && modifiedDamage.GetTotal() > 0 && TryComp<RangedDamageSoundComponent>(otherEntity, out var rangedSound))
        {
            var type = SharedMeleeWeaponSystem.GetHighestDamageSound(modifiedDamage, ProtoManager);

            if (type != null && rangedSound.SoundTypes?.TryGetValue(type, out var damageSoundType) == true)
            {
                Audio.PlayEntity(damageSoundType, filter, otherEntity, true, AudioParams.Default.WithVariation(DamagePitchVariation));
                return;
            }

            if (type != null && rangedSound.SoundGroups?.TryGetValue(type, out var damageSoundGroup) == true)
            {
                Audio.PlayEntity(damageSoundGroup, filter, otherEntity, true, AudioParams.Default.WithVariation(DamagePitchVariation));
                return;
            }
        }

        if (weaponSound != null)
            Audio.PlayEntity(weaponSound, filter, otherEntity, true);
    }

    /// <summary>
    /// Used for animated effects on the client.
    /// </summary>
    [Serializable, NetSerializable]
    public sealed class HitscanEvent : EntityEventArgs
    {
        public List<(NetCoordinates coordinates, Angle angle, SpriteSpecifier Sprite, float Distance)> Sprites = new();
    }
}

/// <summary>
/// Raised when a chamber-mag gun's bolt is opened or closed.
/// </summary>
public record struct BoltStateChangedEvent(EntityUid User, bool Closed); //Mono

/// <summary>
///     Raised directed on the gun before firing to see if the shot should go through.
/// </summary>
/// <remarks>
///     Handling this in server exclusively will lead to mispredicts.
/// </remarks>
/// <param name="User">The user that attempted to fire this gun.</param>
/// <param name="Cancelled">Set this to true if the shot should be cancelled.</param>
/// <param name="ThrowItems">Set this to true if the ammo shouldn't actually be fired, just thrown.</param>
[ByRefEvent]
public record struct AttemptShootEvent(EntityUid User, string? Message, bool Cancelled = false, bool ThrowItems = false);

/// <summary>
///     Raised directed on the gun after firing.
/// </summary>
/// <param name="User">The user that fired this gun.</param>
[ByRefEvent]
public record struct GunShotEvent(EntityUid User, List<(EntityUid? Uid, IShootable Shootable)> Ammo, EntityCoordinates ToCoordinates); // Mono - pass coordinates

public enum EffectLayers : byte
{
    Unshaded,
}

[Serializable, NetSerializable]
public enum AmmoVisuals : byte
{
    Spent,
    AmmoCount,
    AmmoMax,
    HasAmmo, // used for generic visualizers. c# stuff can just check ammocount != 0
    MagLoaded,
    BoltClosed,
}
