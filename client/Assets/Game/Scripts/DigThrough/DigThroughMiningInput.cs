#if UNITY_EDITOR || CLIENT_GAME_DIGTHROUGH
using System.Collections.Generic;
using UnityEngine;

/// <summary>Dig Through input uses the game's HP service; the Voxalon timed mining controller is not active.</summary>
public sealed class DigThroughMiningInput : MonoBehaviour
{
    private DigThroughGameRuntime game;
    private DigThroughBlockDamageService damage;
    private World world;
    private Player player;
    private PlayerInputReader input;
    private BlockTargetingController targeting;
    private DigThroughImpactEffects effects;
    private DigThroughDamageOverlay damageOverlay;
    private float nextHitAt;
    private float chargeStartedAt = -1f;
    private float abilityReadyAt;
    public float AbilityRemaining => Mathf.Max(0f, abilityReadyAt - Time.time);
    public float ChargeProgress => chargeStartedAt < 0f ? 0f : Mathf.Clamp01((Time.time - chargeStartedAt) / .9f);

    public void Initialize(DigThroughGameRuntime runtime, DigThroughBlockDamageService service,
        World targetWorld, Player owner, BlockTargetingController target)
    {
        game = runtime; damage = service; world = targetWorld; player = owner;
        input = owner.InputReader; targeting = target;
        effects = owner.gameObject.AddComponent<DigThroughImpactEffects>();
        effects.Initialize(targetWorld, owner.BlockOutlineMaterial, owner.BlockBreakTextures);
        damageOverlay = owner.gameObject.AddComponent<DigThroughDamageOverlay>();
        damageOverlay.Initialize(service, targetWorld, owner);
        targeting.Highlighter?.SetBreakStage(-1);
    }

    public void ResetForWall()
    {
        nextHitAt = 0f;
        chargeStartedAt = -1f;
        abilityReadyAt = 0f;
        targeting?.Highlighter?.SetBreakStage(-1);
    }

    private void Update()
    {
        if (game == null || !input.GameplayEnabled || game.Progress.completed)
        { chargeStartedAt = -1f; return; }
        if (input.PointerBlocked && !input.MobilePrimaryHeld) return;
        if (input.PrimaryHeld && Time.time >= nextHitAt && targeting.HasTarget)
        {
            nextHitAt = Time.time + game.HitInterval;
            Hit(targeting.TargetPosition.ToBlockPosition(), game.Damage);
        }
        if (game.Progress.wall == 1)
        {
            if (input.SecondaryPressed) chargeStartedAt = Time.time;
            if (input.SecondaryReleased && chargeStartedAt >= 0f)
            {
                float held = Time.time - chargeStartedAt;
                chargeStartedAt = -1f;
                if (held >= .45f) ChargedStrike();
            }
        }
        else if (game.Progress.wall == 2 && input.SecondaryPressed && Time.time >= abilityReadyAt)
        {
            if (ResonanceStrike())
                abilityReadyAt = Time.time + Mathf.Max(2f, 8f - game.Progress.abilityLevel * .6f);
        }
    }

    private bool Hit(BlockPosition cell, int amount)
    {
        int wall = DigThroughWalls.WallAt(cell);
        if (wall < 0 || wall > game.Progress.wall) return false;
        DigThroughDamageResult result = damage.Hit(wall, cell, amount);
        if (!result.Applied) return false;
        player.TriggerSwing(game.HitInterval * .92f);
        if (result.Destroyed) player.PlayBlockBreakSound(result.Block);
        else player.PlayBlockHitSound(result.Block);
        bool aimedCell = targeting.HasTarget && targeting.TargetPosition == cell.ToVector3Int();
        Vector3 normal = targeting.HasTarget ? targeting.TargetHit.Normal : Vector3.back;
        Vector3 point = aimedCell ? targeting.TargetHit.Point :
            (Vector3)cell.ToVector3Int() + Vector3.one * .5f + normal * .49f;
        if (result.Destroyed) effects?.EmitImpact(point, normal, result.Block, true);
        else effects?.EmitBlockPulse(cell.ToVector3Int(), point, normal,
            result.Block, result.Progress);
        return true;
    }

    private void ChargedStrike()
    {
        if (!targeting.HasTarget) return;
        Vector3Int start = targeting.TargetPosition;
        Vector3Int direction = new Vector3Int(
            Mathf.RoundToInt(-targeting.TargetHit.Normal.x),
            Mathf.RoundToInt(-targeting.TargetHit.Normal.y),
            Mathf.RoundToInt(-targeting.TargetHit.Normal.z));
        int depth = 2 + game.Progress.abilityLevel / 2;
        for (int i = 0; i < depth; i++)
            Hit((start + direction * i).ToBlockPosition(), game.Damage * (2 + game.Progress.abilityLevel));
    }

    private bool ResonanceStrike()
    {
        if (!targeting.HasTarget) return false;
        var queue = new Queue<Vector3Int>();
        var visited = new HashSet<Vector3Int>();
        queue.Enqueue(targeting.TargetPosition);
        int limit = 3 + game.Progress.abilityLevel;
        bool hitAny = false;
        while (queue.Count > 0 && limit > 0)
        {
            Vector3Int cell = queue.Dequeue();
            if (!visited.Add(cell) || DigThroughWalls.WallAt(cell.ToBlockPosition()) != game.Progress.wall) continue;
            Items block = (Items)VoxelUtils.GetBlockID(world.GetVoxel(cell));
            if (!DigThroughWalls.IsResonant(block)) continue;
            if (!Hit(cell.ToBlockPosition(), game.Damage * 2)) continue;
            hitAny = true;
            limit--;
            if (visited.Count > 32) break;
            queue.Enqueue(cell + Vector3Int.left);
            queue.Enqueue(cell + Vector3Int.right);
            queue.Enqueue(cell + Vector3Int.up);
            queue.Enqueue(cell + Vector3Int.down);
            queue.Enqueue(cell + new Vector3Int(0, 0, 1));
            queue.Enqueue(cell + new Vector3Int(0, 0, -1));
        }
        return hitAny;
    }

    private void OnDestroy()
    {
        targeting?.Highlighter?.SetBreakStage(-1);
        if (effects != null) Destroy(effects);
        if (damageOverlay != null) Destroy(damageOverlay);
    }
}
#endif
