using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.Windows;

#region Blocks

public enum BlockCategory : byte
{
    Solid,
    Slab,
    Stairs,
    Water,
    Lava,
    Plant,
    Transparent,
    Door,
    Grass,
    Custom
}

public enum BlockPlacementMode : byte
{
    Fixed,
    HorizontalFacing,
    Axis
}



public class BlockType
{
    public Items Id;
    public string Name = "";
    public string NameRu = "";
    public string NameEn = "";
    public string IconPath = "";

    public BlockCategory Category;
    public BlockPlacementMode PlacementMode;
    public string Interaction = "";

    public ToolCategory RequiredTool = ToolCategory.None;

    public int RequiredMiningLevel;

    public ToolCategory EffecientTool = ToolCategory.None;

    public float BreakTime = 1;
    public float BlastResistance = 3;




    public int[][] FaceTextures = new int[1][];
    public byte[][] FaceTints = new byte[1][] { new byte[6] };
    public int[][] FaceOverlayTextures = new int[1][] { new int[6] { -1, -1, -1, -1, -1, -1 } };
    public byte[][] FaceOverlayTints = new byte[1][] { new byte[6] };

    public Vector3[][] Verts = VoxelData.DefaultVertsPack;

    public Func<byte, bool> HasPhysics = BlockPhysicsBehaviours.DefaultHasPhysics;

    public Action<VoxelRaycastHit, Vector3, Vector3Int, Vector3Int, Items, IBlockInteractionContext> place = BlockPlacementBehaviors.DefaultPlacementBehaviour;

    public Action<Vector3Int> interact;

    public Action<Vector3Int, Items,Items> breakBlock = BlockBreakingBehaviours.DefaultBreakingBehavior;

    public Func<BlockType, byte, int, int> GetTextureId = BlockTexturingBehaviors.DefaultVoxelTexture;

    public Func<byte, Bounds> GetCollisionBounds = DefaultBounds;

    // If unset, targeting uses GetCollisionBounds. Compound shapes such as
    // stairs can supply several local boxes without changing voxel traversal.
    public Func<byte, VoxelSelectionShape> GetSelectionShape;

    private static Bounds DefaultBounds(byte state) => new Bounds(Vector3.one * 0.5f, Vector3.one);

    public Texture GetIcon() => string.IsNullOrEmpty(IconPath)
        ? BlockResourceLoader.LoadIcon(Name)
        : GameContent.Load<Texture>(IconPath);

    public AudioClip sound = BlockResourceLoader.LoadSound("Default");


}



public static class BlockRegistry
{
    public static readonly Dictionary<Items, BlockType> Types = new Dictionary<Items, BlockType>();

    public static void Register(Items id, BlockType type)
    {
        type.Id = id;
        Types[id] = type;
    }

    public static void Init()
    {
        Types.Clear();
        foreach (BlockContentDefinition definition in ContentCatalog.Document.blocks)
        {
            if (!Enum.TryParse(definition.category, true, out BlockCategory category)) category = BlockCategory.Solid;
            Enum.TryParse(definition.requiredTool, true, out ToolCategory requiredTool);
            Enum.TryParse(definition.effectiveTool, true, out ToolCategory effectiveTool);
            BlockPlacementMode placementMode = ParsePlacementMode(definition.placement);
            string[] names = definition.textures.Length == 1
                ? new[] { definition.textures[0], definition.textures[0], definition.textures[0], definition.textures[0], definition.textures[0], definition.textures[0] }
                : definition.textures;
            var faces = new int[6];
            var tints = new byte[6];
            var overlays = new int[6] { -1, -1, -1, -1, -1, -1 };
            var overlayTints = new byte[6];
            for (int face = 0; face < faces.Length; face++) faces[face] = BlockTextureLibrary.Instance.ResolveTexture(names[face]);
            if (definition.tints != null && definition.tints.Length > 0)
            {
                string[] tintNames = definition.tints.Length == 1
                    ? new[] { definition.tints[0], definition.tints[0], definition.tints[0], definition.tints[0], definition.tints[0], definition.tints[0] }
                    : definition.tints;
                for (int face = 0; face < tints.Length && face < tintNames.Length; face++)
                    tints[face] = TintMode(tintNames[face]);
            }
            if (definition.overlays != null)
                for (int face = 0; face < overlays.Length && face < definition.overlays.Length; face++)
                    if (!string.IsNullOrEmpty(definition.overlays[face]))
                        overlays[face] = BlockTextureLibrary.Instance.ResolveTexture(definition.overlays[face]);
            if (definition.overlayTints != null)
                for (int face = 0; face < overlayTints.Length && face < definition.overlayTints.Length; face++)
                    overlayTints[face] = TintMode(definition.overlayTints[face]);
            var type = new BlockType
            {
                Name = definition.name,
                NameEn = definition.name,
                NameRu = definition.nameRu,
                IconPath = string.IsNullOrEmpty(definition.icon)
                    ? $"Content/Textures/Block/{definition.textures[0]}"
                    : $"Content/Textures/Item/{definition.icon}",
                Category = category,
                PlacementMode = placementMode,
                Interaction = definition.interaction ?? "",
                BreakTime = definition.breakTime,
                BlastResistance = definition.blastResistance > 0 || definition.id == (int)Items.Dynamite
                    ? definition.blastResistance : category == BlockCategory.Solid ? 3f : .5f,
                RequiredTool = requiredTool,
                RequiredMiningLevel = definition.requiredMiningLevel,
                EffecientTool = effectiveTool,
                FaceTextures = new[] { faces },
                FaceTints = new[] { tints },
                FaceOverlayTextures = new[] { overlays },
                FaceOverlayTints = new[] { overlayTints },
                sound = BlockResourceLoader.LoadSound(requiredTool == ToolCategory.Axe ? "Wood" : requiredTool == ToolCategory.Pickaxe ? "Stone" : "Default")
            };
            if (placementMode == BlockPlacementMode.HorizontalFacing)
                type.GetTextureId = BlockTexturingBehaviors.RotatingVoxelTexture;
            if (category == BlockCategory.Door)
            {
                string upperName = definition.upperTextures != null && definition.upperTextures.Length > 0
                    ? definition.upperTextures[0] : definition.textures[0];
                int upperTexture = BlockTextureLibrary.Instance.ResolveTexture(upperName);
                type.FaceTextures = new[] { faces, new[] { upperTexture, upperTexture, upperTexture,
                    upperTexture, upperTexture, upperTexture } };
                type.Verts = VoxelData.DoorVertsClosedPack;
                type.HasPhysics = BlockPhysicsBehaviours.DoorHasPhysics;
                type.GetCollisionBounds = BlockPhysicsBehaviours.GetDoorBounds;
                type.GetTextureId = BlockTexturingBehaviors.DoorVoxelTexture;
            }
            if (category == BlockCategory.Slab)
            {
                type.Verts = VoxelData.SlabVertsPack;
                type.GetCollisionBounds = BlockPhysicsBehaviours.GetSlabBounds;
            }
            if (category == BlockCategory.Plant) type.HasPhysics = _ => false;
            if (definition.id == 0) type.place = null;
            Register((Items)definition.id, type);
        }
    }

    private static BlockPlacementMode ParsePlacementMode(string value)
    {
        switch (value)
        {
            case "horizontal_facing": return BlockPlacementMode.HorizontalFacing;
            case "axis": return BlockPlacementMode.Axis;
            default: return BlockPlacementMode.Fixed;
        }
    }

    private static byte TintMode(string value)
    {
        switch (value)
        {
            case "grass": return 1;
            case "grass_masked": return 2;
            case "foliage": return 3;
            default: return 0;
        }
    }
}

public static class BlockResourceLoader
{
    public static AudioClip LoadSound(string name)
    {
        return GameContent.Load<AudioClip>($"Sounds/Blocks/{name}");
    }

    public static Texture LoadIcon(string name)
    {
        return GameContent.Load<Texture>($"Icons/Blocks/{name}");
    }
}
public static class BlockPhysicsBehaviours
{
    public static bool DefaultHasPhysics(byte state) => true;

    public static bool DoorHasPhysics(byte state) => true;


    public static Bounds GetDoorBounds(byte state)
    {
        bool isOpened = state >= 8;
        if (isOpened)
        {
            return VoxelData.DoorBounds[(state + 1) % 4];
        }

        return VoxelData.DoorBounds[state % 4];
    }

    public static Bounds GetSlabBounds(byte state)
    {
        float center = state == 2 ? 0.5f : (state == 0 ? 0.25f : 0.75f);

        float sizeY = state == 2 ? 1f : 0.5f;

        return new Bounds(
            center: new Vector3(0.5f, center, 0.5f),
            size: new Vector3(1f, sizeY, 1f)
        );
    }


    
}


public static class BlockPlacementBehaviors
{
    public static void SaplingPlacementBehaviour(VoxelRaycastHit hit, Vector3 hitPoint, Vector3Int targetPos, Vector3Int placePos, Items selectedBlock, IBlockInteractionContext player)
    {
        World world = World.Instance;
        ushort voxelInPos = world.GetVoxel(placePos);
        ushort voxelBelow = world.GetVoxel(placePos + Vector3Int.down);

        if (voxelInPos != 0)
        {
            Debug.Log("Sapling can be placed only in empty space.");
            return;
        }
        if (voxelBelow != (ushort)Items.Dirt
            && voxelBelow != (ushort)Items.Grass)
            //&& voxelBelow != (ushort)Items.InfectedGrass
            //&& voxelBelow != (ushort)Items.SnowGrass)
        {
            Debug.Log("Sapling can be placed only on dirt or grass.");
            return;
        }

        // 1) Сформировать параметры дерева как в Structure
        Tree tree = BuildTreeFromSapling(selectedBlock);

        // 2) Сгенерировать набор модов через Structure.MakeTree(...)
        var q = new Queue<VoxelMod>();
        Structure.MakeTree(placePos+Vector3.down, q, tree); // выбор формы/блоков — внутри Structure. :contentReference[oaicite:0]{index=0}

        // 3) Применить изменения батчем как в TNT
        var mods = new List<VoxelMod>(q);

        // 4) SFX + расход предмета
        player.PlayBlockSound(selectedBlock);
        player.ConsumeSelectedItem(selectedBlock);
    }

    // ----------------- helpers -----------------

    private static Tree BuildTreeFromSapling(Items sapling)
    {
        // Значения высот можно подправить под баланс.
        //switch (sapling)
        //{
        //    case Items.OakSapling:
        //        return new Tree
        //        {
        //            treeType = TreeType.Oak,
        //            minTrunkHeight = 4,
        //            maxTrunkHeight = 6,
        //            trunkBlock = Items.Oak,
        //            leavesBlock = Items.Leaves,
        //        };

        //    default: // запасной вариант — дуб
        //        return new Tree
        //        {
        //            treeType = TreeType.Oak,
        //            minTrunkHeight = 4,
        //            maxTrunkHeight = 6,
        //            trunkBlock = Items.Oak,
        //            leavesBlock = Items.Leaves
        //        };
        //}
        return null;
    }

    public static void TNTPlacementBehaviour(VoxelRaycastHit hit, Vector3 hitPoint, Vector3Int targetPos, Vector3Int placePos, Items selectedBlock, IBlockInteractionContext player)
    {
        


        player.ConsumeSelectedItem(selectedBlock);

    }
    public static void DefaultPlacementBehaviour(VoxelRaycastHit hit, Vector3 hitPoint, Vector3Int targetPos, Vector3Int placePos, Items selectedBlock, IBlockInteractionContext player)
    {

        World world = World.Instance;

        Vector3 playerPos = player.Position;
        Vector3 direction = (playerPos - placePos).normalized;
        direction.y = 0f;

        

        int blockState = 0;

        ushort voxelInPos = world.GetVoxel(placePos);


        

        if (voxelInPos != 0)
        {
            return;
        }

        

        world.GetChunkFromVector3(placePos).EditVoxelWithState(placePos, selectedBlock, (byte)blockState);
        player.PlayBlockSound(selectedBlock);
        player.ConsumeSelectedItem(selectedBlock);

    }

    public static void RotatingPlacementBehaviour(VoxelRaycastHit hit, Vector3 hitPoint, Vector3Int targetPos, Vector3Int placePos, Items selectedBlock, IBlockInteractionContext player)
    {
        World world = World.Instance;

        Vector3 playerPos = player.Position;
        Vector3 direction = (playerPos - placePos).normalized;
        direction.y = 0f;

        float angle = Vector3.SignedAngle(Vector3.forward, direction, Vector3.up);

        int blockState = 0;
        if (angle >= -45 && angle < 45)
            blockState = 0; // forward
        else if (angle >= 45 && angle < 135)
            blockState = 3; // right
        else if (angle >= -135 && angle < -45)
            blockState = 1; // left
        else
            blockState = 2; // back

        ushort voxelInPos = world.GetVoxel(placePos);

        if (voxelInPos != 0)
        {
            return;
        }

        world.GetChunkFromVector3(placePos).EditVoxelWithState(placePos, selectedBlock, (byte)blockState);
        player.PlayBlockSound(selectedBlock);
        player.ConsumeSelectedItem(selectedBlock);
    }

    public static void SlabPlacementBehaviour(VoxelRaycastHit hit, Vector3 hitPoint, Vector3Int targetPos, Vector3Int placePos, Items selectedBlock, IBlockInteractionContext player)
    {
        World world = World.Instance;
        byte newState;
        float centerY;

        // Проверка: если в месте установки уже есть блок, и это не совместимая половинчатая плита — не ставим
        ushort voxelInPos = world.GetVoxel(placePos);
        byte existingId = VoxelUtils.GetBlockID(voxelInPos);
        byte existingState = VoxelUtils.GetBlockState(voxelInPos);

        if (voxelInPos != 0 &&
            (existingId != (byte)selectedBlock || existingState == 2))
        {
            return;
        }

        // --- ВЕРТИКАЛЬНАЯ установка (верх/низ) ---
        if (Mathf.Abs(hit.Normal.y) >= 0.49f)
        {
            foreach (var pos in new[] { targetPos, placePos })
            {
                ushort voxel = world.GetVoxel(pos);
                byte id = VoxelUtils.GetBlockID(voxel);
                byte state = VoxelUtils.GetBlockState(voxel);

                if (id == (byte)selectedBlock && state < 2 &&
                    BlockRegistry.Types.TryGetValue((Items)id, out var type) &&
                    type.Category == BlockCategory.Slab)
                {
                    Vector3 localNormal = (pos == targetPos) ? hit.Normal : -hit.Normal;
                    Vector3 localHitPoint = (pos == targetPos) ? hitPoint : hitPoint + localNormal * 0.5f;

                    bool fromDown = localNormal.y < -0.5f;
                    bool fromUp = localNormal.y > 0.5f;

                    if ((state == 1 && fromDown) || (state == 0 && fromUp))
                    {
                        world.GetChunkFromVector3(pos).EditVoxelWithState(pos, selectedBlock, 2);
                        player.PlayBlockSound(selectedBlock);
                        player.ConsumeSelectedItem(selectedBlock);
                        return;
                    }
                }
            }

            newState = hit.Normal.y < 0 ? (byte)1 : (byte)0;
            world.GetChunkFromVector3(placePos).EditVoxelWithState(placePos, selectedBlock, newState);
            player.PlayBlockSound(selectedBlock);
            player.ConsumeSelectedItem(selectedBlock);
            return;
        }
        else // --- ГОРИЗОНТАЛЬНАЯ установка (боковая грань) ---
        {
            ushort voxel = world.GetVoxel(placePos);
            byte id = VoxelUtils.GetBlockID(voxel);
            byte state = VoxelUtils.GetBlockState(voxel);

            if (id == (byte)selectedBlock && state < 2 &&
                BlockRegistry.Types.TryGetValue((Items)id, out var type) &&
                type.Category == BlockCategory.Slab)
            {
                centerY = placePos.y + 0.5f;
                bool fromDown = hitPoint.y < centerY;
                bool fromUp = hitPoint.y > centerY;

                if ((state == 1 && fromDown) || (state == 0 && fromUp))
                {
                    world.GetChunkFromVector3(placePos).EditVoxelWithState(placePos, selectedBlock, 2);
                    player.PlayBlockSound(selectedBlock);
                    player.ConsumeSelectedItem(selectedBlock);
                    return;
                }
            }

            centerY = placePos.y + 0.5f;
            newState = hitPoint.y >= centerY ? (byte)1 : (byte)0;
            world.GetChunkFromVector3(placePos).EditVoxelWithState(placePos, selectedBlock, newState);
            player.PlayBlockSound(selectedBlock);
            player.ConsumeSelectedItem(selectedBlock);
            return;
        }
    }


    public static void DoorPlacementBehavior(VoxelRaycastHit hit, Vector3 hitPoint, Vector3Int targetPos, Vector3Int placePos, Items selectedBlock, IBlockInteractionContext player)
    {
        World world = World.Instance;

        Vector3 playerPos = player.Position;
        Vector3 direction = (playerPos - placePos).normalized;
        direction.y = 0f;

        float angle = Vector3.SignedAngle(Vector3.forward, direction, Vector3.up);

        byte directionState;
        if (angle >= -45 && angle < 45)
            directionState = 0; // север
        else if (angle >= 45 && angle < 135)
            directionState = 3; // восток
        else if (angle >= -135 && angle < -45)
            directionState = 1; // запад
        else
            directionState = 2; // юг

        Vector3Int belowPos = placePos + Vector3Int.down;
        Vector3Int abovePos = placePos + Vector3Int.up;

        ushort belowVoxel = world.GetVoxel(belowPos);
        byte belowBlockID = VoxelUtils.GetBlockID(belowVoxel);

        ushort aboveVoxel = world.GetVoxel(abovePos);
        byte aboveBlockID = VoxelUtils.GetBlockID(aboveVoxel);

        // === Попытка установки "снизу вверх" ===
        if (belowBlockID != 0 && aboveBlockID == 0)
        {
            byte lowerState = directionState;
            byte upperState = (byte)(directionState + 4);

            world.GetChunkFromVector3(placePos).EditVoxelWithState(placePos, selectedBlock, lowerState);
            world.GetChunkFromVector3(abovePos).EditVoxelWithState(abovePos, selectedBlock, upperState);
            player.ConsumeSelectedItem(selectedBlock);
            return;
        }

        // === Попытка установки "сверху вниз" ===
        Vector3Int midPos = placePos + Vector3Int.down;
        Vector3Int basePos = placePos + Vector3Int.down * 2;

        ushort midVoxel = world.GetVoxel(midPos);
        ushort baseVoxel = world.GetVoxel(basePos);
        byte midID = VoxelUtils.GetBlockID(midVoxel);
        byte baseID = VoxelUtils.GetBlockID(baseVoxel);

        if (midID == 0 && baseID != 0)
        {
            byte lowerState = directionState;
            byte upperState = (byte)(directionState + 4);

            world.GetChunkFromVector3(midPos).EditVoxelWithState(midPos, selectedBlock, lowerState);
            world.GetChunkFromVector3(placePos).EditVoxelWithState(placePos, selectedBlock, upperState);
            player.ConsumeSelectedItem(selectedBlock);
            return;
        }

        // Ни одно условие не выполнено — дверь не ставится
    }


}




public static class BlockInteractionBehaviors
{

    
    public static void DefaultInteractionBehavior(Vector3Int position)
    {
        Debug.Log("Default interaction behavior executed.");
    }

    public static void ChestInteractionBehavior(Vector3Int position)
    {
        Debug.Log($"Chest interaction behavior executed. {position.x} {position.y} {position.z}");
    }

    public static void FurnaceInteractionBehavior(Vector3Int position)
    {
        Debug.Log($"Furnace interaction behavior executed. {position.x} {position.y} {position.z}");
    }

    public static void DoorInteractionBehavior(Vector3Int position)
    {
        Debug.Log($"Door interaction behavior executed. {position.x} {position.y} {position.z}");

        ushort voxel = World.Instance.GetVoxel(position);
        byte blockState = VoxelUtils.GetBlockState(voxel);
        Items block = (Items)VoxelUtils.GetBlockID(voxel);

        bool isBottom = blockState % 8 < 4;
        Vector3Int otherPos = isBottom ? position + Vector3Int.up : position + Vector3Int.down;

        ushort otherVoxel = World.Instance.GetVoxel(otherPos);
        Items otherBlock = (Items)VoxelUtils.GetBlockID(otherVoxel);
        byte otherState = VoxelUtils.GetBlockState(otherVoxel);

        byte newState = (byte)((blockState + 8) % 16);
        byte newOtherState = (byte)((otherState + 8) % 16);

        World.Instance.GetChunkFromVector3(position).EditVoxelWithState(position, block, newState);
        World.Instance.GetChunkFromVector3(otherPos).EditVoxelWithState(otherPos, otherBlock, newOtherState);
    }


}

public static class BlockBreakingBehaviours
{
    public static void DefaultBreakingBehavior(Vector3Int position, Items block,Items itemInHand)
    {
        World world = World.Instance;
        if (world == null || !BlockRegistry.Types.TryGetValue(block, out BlockType blockType))
            return;

        Chunk chunk = world.GetChunkFromVector3(position);
        if (chunk == null)
            return;

        IReadOnlyList<LootTableCatalog.Stack> drops = ResolveDrops(blockType, block, itemInHand);
        chunk.EditVoxelWithState(position, Items.Empty, 0);

        foreach (LootTableCatalog.Stack drop in drops)
        {
            world.GenerateBlock(new InventoryItem { Item = drop.Item, Count = drop.Count },
                (Vector3)position + Vector3.one * .5f, true, "", true, false);
        }
    }

    public static IReadOnlyList<LootTableCatalog.Stack> ResolveDrops(BlockType blockType, Items block, Items itemInHand)
    {
        if (blockType == null)
            return System.Array.Empty<LootTableCatalog.Stack>();

        ToolCategory tool = ToolCategory.None;
        float miningSpeed = 1f;
        int miningLevel = 0;
        if (ItemRegistry.Types.TryGetValue(itemInHand, out ItemType itemType))
        {
            if (itemType.Attributes.TryGetValue(AttributeKeys.ToolCategory, out object toolValue))
                tool = (ToolCategory)toolValue;
            if (itemType.Attributes.TryGetValue(AttributeKeys.MiningSpeed, out object speedValue))
                miningSpeed = System.Convert.ToSingle(speedValue);
            if (itemType.Attributes.TryGetValue(AttributeKeys.MiningLevel, out object levelValue))
                miningLevel = System.Convert.ToInt32(levelValue);
        }

        MiningRuleResult mining = MiningRules.Resolve(
            new MiningBlockDefinition(blockType.BreakTime, blockType.RequiredTool,
                blockType.EffecientTool, blockType.RequiredMiningLevel),
            new MiningItemDefinition(tool, miningSpeed, miningLevel));
        return mining.CanHarvestLoot
            ? LootTableCatalog.Resolve((int)block)
            : System.Array.Empty<LootTableCatalog.Stack>();
    }
    public static void DoorBreakingBehavior(Vector3Int position, Items block, Items itemInHand)
    {
        World world = World.Instance;
        //MovementNavigator navigator = MovementNavigator.Instance;

        // Получаем данные о блоке
        if (!BlockRegistry.Types.TryGetValue(block, out BlockType blockType))
            return;

        // Определяем — нижняя или верхняя часть двери
        ushort voxel = world.GetVoxel(position);
        byte state = VoxelUtils.GetBlockState(voxel);

        Vector3Int otherPartPos;
        if (state < 4)
        {
            // нижняя часть — вторая выше
            otherPartPos = position + Vector3Int.up;
        }
        else
        {
            // верхняя часть — вторая ниже
            otherPartPos = position + Vector3Int.down;
        }

        // Удаляем обе части
        Chunk primary = world.GetChunkFromVector3(position);
        Chunk secondary = world.GetChunkFromVector3(otherPartPos);
        if (primary == null || secondary == null) return;
        IReadOnlyList<LootTableCatalog.Stack> drops = ResolveDrops(blockType, block, itemInHand);
        primary.EditVoxelWithState(position, Items.Empty, 0);
        secondary.EditVoxelWithState(otherPartPos, Items.Empty,0);

        // Удаляем из навигации
        //navigator.RemoveBlock(position);
        //navigator.RemoveBlock(otherPartPos);

        foreach (LootTableCatalog.Stack drop in drops)
            world.GenerateBlock(new InventoryItem { Item = drop.Item, Count = drop.Count },
                (Vector3)position + Vector3.one * .5f, true, "", true, false);
    }

    public static void CoalBreakingBehavior(Vector3Int position, Items block, Items itemInHand)
    {
        DefaultBreakingBehavior(position, block, itemInHand);
    }
}

public static class BlockTexturingBehaviors
{

    public static int DefaultVoxelTexture(BlockType blockType, byte blockState, int face)
    {
        if (blockType == null || blockType.FaceTextures.Length == 0 || blockType.FaceTextures[0].Length < 6)
            return -1;


        return blockType.FaceTextures[0][face];


    }
    public static int RotatingVoxelTexture(BlockType blockType, byte blockState, int face)
    {
        if (blockType == null || blockType.FaceTextures.Length == 0 || blockType.FaceTextures[0].Length < 6)
            return -1;

        // Верх и низ — не вращаются
        if (face == 2 || face == 3)
            return blockType.FaceTextures[0][face];

        // Вычисление поворота
        int rotation = blockState % 4;
        rotation = Mathf.Clamp(rotation, 0, 3);

        int[] fromFaces = new int[] { 0, 1, 4, 5 };
        int localIndex = Array.IndexOf(fromFaces, face);

        if (localIndex == -1)
            return blockType.FaceTextures[0][face]; // fallback

        int rotatedFace = SideFaceRotationMap[rotation][localIndex];
        return blockType.FaceTextures[0][rotatedFace];
    }
    public static int FurnaceVoxelTexture(BlockType blockType, byte blockState, int face)
    {


        int textureSetIndex = blockState / 4;

        if (blockType.FaceTextures.Length <= textureSetIndex || blockType.FaceTextures[textureSetIndex].Length < 6)
            return -1;

        int[] faceTextures = blockType.FaceTextures[textureSetIndex];

        if (face == 2 || face == 3)
            return faceTextures[face];

        int rotation = blockState % 4;
        rotation = Mathf.Clamp(rotation, 0, 3);

        int[] fromFaces = new int[] { 0, 1, 4, 5 };
        int localIndex = Array.IndexOf(fromFaces, face);

        if (localIndex == -1)
            return faceTextures[face];

        int rotatedFace = SideFaceRotationMap[rotation][localIndex];
        return faceTextures[rotatedFace];
    }
    public static int DoorVoxelTexture(BlockType blockType, byte blockState, int face)
    {

        bool isOpened = blockState >= 8;

        int textureSetIndex = blockState / 4 % 2;

        if (blockType.FaceTextures.Length <= textureSetIndex || blockType.FaceTextures[textureSetIndex].Length < 6)
            return -1;

        int[] faceTextures = blockType.FaceTextures[textureSetIndex];

        if (face == 2 || face == 3)
            return faceTextures[face];

        int rotation = blockState % 4;
        if (isOpened)
            rotation = (rotation + 1) % 4;
        rotation = Mathf.Clamp(rotation, 0, 3);

        int[] fromFaces = new int[] { 0, 1, 4, 5 };
        int localIndex = Array.IndexOf(fromFaces, face);

        if (localIndex == -1)
            return faceTextures[face];

        int rotatedFace = SideFaceRotationMap[rotation][localIndex];
        return faceTextures[rotatedFace];
    }

    public static int PlantVoxelTexture(BlockType blockType, byte blockState, int face)
    {
        return blockType.FaceTextures[0][blockState];
    }


    private static readonly int[][] SideFaceRotationMap = new int[][]
{

    new int[] { 0, 1, 4, 5 },
    new int[] { 4, 5, 1, 0 },
    new int[] { 1, 0, 5, 4 },
    new int[] { 5, 4, 0, 1 }
};


}

#endregion
