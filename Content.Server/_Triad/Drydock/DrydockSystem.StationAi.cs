using System.Collections.Generic;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Silicons.StationAi;
using Robust.Shared.GameObjects;

namespace Content.Server._Triad.Drydock;

/// <summary>
/// A station AI's eye is a save: false entity, so the core and the brain watching through it would
/// be written pointing at nothing. The store blanks those references and an abort puts them back.
/// </summary>
public sealed partial class DrydockSystem
{
    [Dependency] private SharedEyeSystem _eye = default!;
    [Dependency] private SharedMoverController _mover = default!;

    private void DetachStationAiEyes(DrydockStoreContext ctx)
    {
        var tree = _fidelity.GridTreeList(ctx.GridUid);
        var eyes = new HashSet<EntityUid>();

        foreach (var uid in tree)
        {
            if (!TryComp<StationAiCoreComponent>(uid, out var core) || core.RemoteEntity is not { } eye)
                continue;

            ctx.DetachedAiEyes.Add(new DrydockDetachedAiEye(uid, eye, DrydockAiEyeLink.Core));
            eyes.Add(eye);
            core.RemoteEntity = null;
            Dirty(uid, core);
        }

        if (eyes.Count == 0)
            return;

        foreach (var uid in tree)
        {
            if (TryComp<EyeComponent>(uid, out var eyeComp) && eyeComp.Target is { } target && eyes.Contains(target))
            {
                ctx.DetachedAiEyes.Add(new DrydockDetachedAiEye(uid, target, DrydockAiEyeLink.EyeTarget));
                _eye.SetTarget(uid, null, eyeComp);
            }

            if (TryComp<RelayInputMoverComponent>(uid, out var relay) && eyes.Contains(relay.RelayEntity))
            {
                ctx.DetachedAiEyes.Add(new DrydockDetachedAiEye(uid, relay.RelayEntity, DrydockAiEyeLink.Relay));
                RemComp(uid, relay);
            }
        }
    }

    private void ReattachStationAiEyes(DrydockStoreContext ctx)
    {
        foreach (var (owner, eye, link) in ctx.DetachedAiEyes)
        {
            if (TerminatingOrDeleted(owner) || TerminatingOrDeleted(eye))
                continue;

            switch (link)
            {
                case DrydockAiEyeLink.Core when TryComp<StationAiCoreComponent>(owner, out var core):
                    core.RemoteEntity = eye;
                    Dirty(owner, core);
                    break;
                case DrydockAiEyeLink.EyeTarget when TryComp<EyeComponent>(owner, out var eyeComp):
                    _eye.SetTarget(owner, eye, eyeComp);
                    break;
                case DrydockAiEyeLink.Relay:
                    _mover.SetRelay(owner, eye);
                    break;
            }
        }

        ctx.DetachedAiEyes.Clear();
    }
}

public enum DrydockAiEyeLink : byte
{
    Core,
    EyeTarget,
    Relay,
}

public readonly record struct DrydockDetachedAiEye(EntityUid Owner, EntityUid Eye, DrydockAiEyeLink Link);
