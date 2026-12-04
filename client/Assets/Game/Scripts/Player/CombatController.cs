using UnityEngine;

public interface IEntityTargetResolver
{
    bool TryResolveTarget(Ray ray, float reach, out uint entityId);
}

public sealed class CombatController : MonoBehaviour
{
    private ICombatActions actions;
    private IEntityTargetResolver targets;
    private float reach;

    public void Initialize(ICombatActions combatActions, IEntityTargetResolver targetResolver, float maximumReach)
    { actions = combatActions; targets = targetResolver; reach = maximumReach; }

    public SessionActionResult AttackFrom(Camera view)
    {
        if (actions == null || targets == null || view == null) return SessionActionResult.Rejected(SessionRejectionReason.Unsupported);
        return TryGetTarget(view, out uint entityId)
            ? actions.AttackEntity(new AttackEntityCommand(entityId))
            : SessionActionResult.Rejected(SessionRejectionReason.InvalidPosition);
    }

    public bool TryAttackTargetFrom(Camera view, out SessionActionResult result)
    {
        result = SessionActionResult.Rejected(SessionRejectionReason.InvalidPosition);
        if (actions == null || !TryGetTarget(view, out uint entityId)) return false;
        result = actions.AttackEntity(new AttackEntityCommand(entityId));
        return true;
    }

    private bool TryGetTarget(Camera view, out uint entityId)
    {
        entityId = 0;
        if (targets == null || view == null) return false;
        Ray ray = view.ScreenPointToRay(new Vector3(Screen.width * .5f, Screen.height * .5f));
        return targets.TryResolveTarget(ray, reach, out entityId);
    }
}
