using UnityEngine;

public class Node
{
    public bool walkable;                // Есть ли хотя бы один воздух над твёрдым блоком
    public int walkableSpace;            // Кол-во воздушных блоков над (максимум 5)
    public Vector3 worldPosition;        // Мировая позиция узла (на твёрдом блоке)
    public int gridX, gridY, gridZ;      // Координаты в сетке чанка

    // A* (опционально, если будешь использовать)
    public int gCost;
    public int hCost;
    
    public Node parent;

    public Node(bool _walkable, int _walkableSpace, Vector3 _worldPosition, int _gridX, int _gridY, int _gridZ)
    {
        walkable = _walkable;
        walkableSpace = _walkableSpace;
        worldPosition = _worldPosition;
        gridX = _gridX;
        gridY = _gridY;
        gridZ = _gridZ;
    }

    public int fCost => gCost + hCost;
}