#if UNITY_EDITOR || CLIENT_GAME_VOXALONONLINE
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public static class ContainerGridBuilder
{
    public static IReadOnlyList<ContainerSlotView> CreateGrid(Transform parent, ContainerAddress container,
        int firstSlot, int slotCount, int columns, ContainerCollection containers, IInventoryActions actions,
        ContainerSlotStyle? style = null, Vector2? spacing = null)
    {
        if (parent == null) throw new ArgumentNullException(nameof(parent));
        if (firstSlot < 0) throw new ArgumentOutOfRangeException(nameof(firstSlot));
        if (slotCount <= 0) throw new ArgumentOutOfRangeException(nameof(slotCount));
        if (columns <= 0) throw new ArgumentOutOfRangeException(nameof(columns));

        GridLayoutGroup grid = parent.GetComponent<GridLayoutGroup>() ?? parent.gameObject.AddComponent<GridLayoutGroup>();
        ContainerSlotStyle appearance = style ?? ContainerSlotStyle.Minecraft;
        grid.cellSize = appearance.Size;
        grid.spacing = spacing ?? new Vector2(4f, 4f);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = columns;

        var result = new List<ContainerSlotView>(slotCount);
        for (int offset = 0; offset < slotCount; offset++)
            result.Add(ContainerSlotFactory.Create(parent,
                new ContainerSlotAddress(container, firstSlot + offset), containers, actions, appearance));
        return result;
    }
}

#endif
