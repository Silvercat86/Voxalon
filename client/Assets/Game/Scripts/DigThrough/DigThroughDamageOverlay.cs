#if UNITY_EDITOR || CLIENT_GAME_DIGTHROUGH
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>One crack mesh per damaged block, kept in world space until that block breaks.</summary>
public sealed class DigThroughDamageOverlay : MonoBehaviour
{
    private readonly Dictionary<BlockPosition, BlockHighlighter> views =
        new Dictionary<BlockPosition, BlockHighlighter>();
    private DigThroughBlockDamageService damage;
    private World world;
    private Player player;

    public bool HasOverlay(BlockPosition cell) => views.ContainsKey(cell);

    public void Initialize(DigThroughBlockDamageService source, World targetWorld, Player owner)
    {
        damage = source;
        world = targetWorld;
        player = owner;
        damage.BlockHit += OnBlockHit;
    }

    private void OnBlockHit(int wall, BlockPosition cell, DigThroughDamageResult result)
    {
        if (result.Destroyed)
        {
            Remove(cell);
            return;
        }
        Vector3Int position = cell.ToVector3Int();
        ushort voxel = world.GetVoxel(position);
        if (VoxelUtils.GetBlockID(voxel) == 0) return;
        if (!views.TryGetValue(cell, out BlockHighlighter view) || view == null)
        {
            var target = new GameObject($"DigThroughDamage_{cell.X}_{cell.Y}_{cell.Z}");
            SceneManager.MoveGameObjectToScene(target, world.gameObject.scene);
            view = target.AddComponent<BlockHighlighter>();
            view.Configure(player.BlockOutlineMaterial, player.BlockOutlineTexture,
                player.BlockBreakTextures);
            view.inflateAmount = Vector3.one * .018f;
            views[cell] = view;
        }
        view.transform.position = position;
        view.blockId = VoxelUtils.GetBlockID(voxel);
        view.blockState = VoxelUtils.GetBlockState(voxel);
        view.UpdateMesh();
        view.SetBreakStage(Mathf.Clamp(Mathf.FloorToInt(result.Progress * 10f), 0, 9));
    }

    private void Remove(BlockPosition cell)
    {
        if (!views.TryGetValue(cell, out BlockHighlighter view)) return;
        views.Remove(cell);
        if (view == null) return;
        view.gameObject.SetActive(false);
        Destroy(view.gameObject);
    }

    public void Clear()
    {
        foreach (BlockHighlighter view in views.Values)
        {
            if (view == null) continue;
            view.gameObject.SetActive(false);
            Destroy(view.gameObject);
        }
        views.Clear();
    }

    private void OnDestroy()
    {
        if (damage != null) damage.BlockHit -= OnBlockHit;
        Clear();
    }
}
#endif
