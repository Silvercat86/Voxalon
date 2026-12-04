using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using static UnityEngine.GraphicsBuffer;

public class MovementNavigator : MonoBehaviour
{
    public static MovementNavigator Instance { get; private set; }

    public Node[,,] grid;
    private World _world;
    public Transform target;
    public Vector3 gridPosition;
    public Transform player;
    public bool isDebug = false;
    public bool isGridSet = false;
    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }

    void Start()
    {
        _world = World.Instance;
        //  target = GameObject.Find("Villeger").transform;
        //  player = GameObject.Find("Player").transform;

    }

    // Update is called once per frame
    void Update()
    {
    }

    [ContextMenu("Generate Path")]

    public void Test()
    {
        Invoke("SetGrid", 10);


    }

    public Vector3[] GeneratePath(Vector3 startPos, Vector3 targetPos)
    {


        if (grid == null)
        {
            Debug.Log("Grid is null, skipping path generation.");
            isGridSet = false;
            SetGrid();

            return null;
        }







        startPos.y = Mathf.Clamp(startPos.y, 15, 34.9f);
        targetPos.y = Mathf.Clamp(targetPos.y, 15, 34.9f);

        Node startNode = GetNodeFromVector(startPos);
        Node targetNode = GetNodeFromVector(targetPos);

        if (startNode == null || targetNode == null)
        {
            Debug.Log($"Pathfinding failed - invalid nodes. Start: {startNode}, Target: {targetNode}");
            Debug.DrawLine(startPos, startPos + Vector3.up * 100, Color.red, 10);
            Debug.DrawLine(targetPos, targetPos + Vector3.up * 100, Color.green, 10);
            return null;
        }



        List<Node> path = FindPath(startNode, targetNode);

        if (path != null && path.Count > 0)
        {

            //Debug.Log($"Path found with {path.Count} nodes.");
            Vector3[] vectorPath = path.ConvertAll(node => node.worldPosition + new Vector3(0.5f, 1f, 0.5f)).ToArray();
            //ShowPath(path);
            ShowPathFromVectors(vectorPath);
            return vectorPath;

        }
        else
        {
            Debug.Log("No path found!");
        }
        return null;
    }

    public void ClearPathData()
    {
        if (grid == null) return;

        for (int x = 0; x < grid.GetLength(0); x++)
        {
            for (int y = 0; y < grid.GetLength(1); y++)
            {
                for (int z = 0; z < grid.GetLength(2); z++)
                {
                    Node node = grid[x, y, z];
                    if (node != null)
                    {
                        node.gCost = 0;
                        node.hCost = 0;
                        node.parent = null;
                    }
                }
            }
        }
    }




    [ContextMenu("Set Grid")]
    public void SetGrid()
    {
        if (!isGridSet)
        {
          //  Debug.Log("Setting grid...");
            isGridSet = true;
            ChunkCoord targetChunk = new ChunkCoord(61, 65);
            ChunkCoord thisChunk = new ChunkCoord(65, 62);

            List<Chunk> chunksBetween = new List<Chunk>();

            int minX = Mathf.Min(thisChunk.x, targetChunk.x);
            int maxX = Mathf.Max(thisChunk.x, targetChunk.x);
            int minZ = Mathf.Min(thisChunk.z, targetChunk.z);
            int maxZ = Mathf.Max(thisChunk.z, targetChunk.z);

            for (int x = minX; x <= maxX; x++)
            {
                for (int z = minZ; z <= maxZ; z++)
                {
                    Chunk chunk = _world.GetChunkFromVector3(new Vector3(x * VoxelData.ChunkWidth, 0, z * VoxelData.ChunkWidth));
                    if (chunk != null)
                    {
                        chunksBetween.Add(chunk);
                    }
                }
            }

            int totalWidth = (maxX - minX + 1) * VoxelData.ChunkWidth;
            int totalHeight = 20;
            int totalDepth = (maxZ - minZ + 1) * VoxelData.ChunkWidth;

            gridPosition = new Vector3(minX * VoxelData.ChunkWidth, 15, minZ * VoxelData.ChunkWidth);
            Node[,,] combinedGrid = new Node[totalWidth, totalHeight, totalDepth];

            foreach (Chunk chunk in chunksBetween)
            {
                if (chunk == null) continue;

                ushort[,,] chunkGrid = chunk.VoxelMap;//chunk._grid;
                if (chunkGrid == null) continue;

                int chunkOffsetX = chunk.Coord.x - minX;
                int chunkOffsetZ = chunk.Coord.z - minZ;

                for (int x = 0; x < VoxelData.ChunkWidth; x++)
                {
                    for (int y = 15; y < 35; y++)
                    {
                        for (int z = 0; z < VoxelData.ChunkWidth; z++)
                        {
                            ushort block = chunkGrid[x, y, z];

                            int gridX = x + chunkOffsetX * VoxelData.ChunkWidth;
                            int gridY = y - 15;
                            int gridZ = z + chunkOffsetZ * VoxelData.ChunkWidth;

                            if (block == 0) continue;



                            bool isWalkable = true;

                            if (chunkGrid[x, y + 1, z] != 0 || chunkGrid[x, y + 2, z] != 0)
                            {
                                isWalkable = false;
                            }

                            Node node;

                            if (!isWalkable)
                            {
                                node = new Node(false, 0, new Vector3(gridX + gridPosition.x, y, gridZ + gridPosition.z), gridX, gridY, gridZ);
                            }
                            else
                            {
                                node = new Node(isWalkable, 2, new Vector3(gridX + gridPosition.x, y, gridZ + gridPosition.z), gridX, gridY, gridZ);

                            }


                            if (gridX >= 0 && gridX < totalWidth &&
                                gridY >= 0 && gridY < totalHeight &&
                                gridZ >= 0 && gridZ < totalDepth)
                            {
                                combinedGrid[gridX, gridY, gridZ] = node;
                            }
                        }
                    }
                }
            }
            grid = combinedGrid;
        //    Debug.Log($"Grid set with dimensions: {grid.GetLength(0)} x {grid.GetLength(1)} x {grid.GetLength(2)}");
            //ShowGrid();
        }

    }


    public void SetBlock(Vector3 position)
    {
        int x = Mathf.FloorToInt(position.x - gridPosition.x);
        int y = Mathf.FloorToInt(position.y - gridPosition.y);
        int z = Mathf.FloorToInt(position.z - gridPosition.z);

        if (x < 0 || x >= grid.GetLength(0) || y < 0 || y >= grid.GetLength(1) || z < 0 || z >= grid.GetLength(2))
        {
         //   Debug.Log("Position out of bounds");
            return;
        }

        if (GetNodeFromIndex(x, y, z) != null)
        {
          //  Debug.Log("Node already exists");
            return;
        }

        if (GetNodeFromIndex(x, y + 1, z) == null && GetNodeFromIndex(x, y + 2, z) == null)
        {
            grid[x, y, z] = new Node(true, 2, position, x, y, z);
        }
        else
        {
            grid[x, y, z] = new Node(false, 0, position, x, y, z);
        }



        if (GetNodeFromIndex(x, y - 1, z) != null)
        {
            grid[x, y - 1, z].walkable = false;
        }
        if (GetNodeFromIndex(x, y - 2, z) != null)
        {
            grid[x, y - 2, z].walkable = false;
        }

        Debug.Log($"Block set at {position} with walkable: {grid[x, y, z].walkable}");

    }

    public void RemoveBlock(Vector3 position)
    {
        int x = Mathf.FloorToInt(position.x - gridPosition.x);
        int y = Mathf.FloorToInt(position.y - gridPosition.y);
        int z = Mathf.FloorToInt(position.z - gridPosition.z);

        if (x < 0 || x >= grid.GetLength(0) || y < 0 || y >= grid.GetLength(1) || z < 0 || z >= grid.GetLength(2))
        {
            Debug.Log("Position out of bounds");
            return;
        }

        if (GetNodeFromIndex(x, y, z) == null)
        {
            Debug.Log("Node already broken");
            return;
        }

        grid[x, y, z] = null;



        if (GetNodeFromIndex(x, y - 1, z) != null)
        {
            grid[x, y - 1, z].walkable = true;
        }

        if (GetNodeFromIndex(x, y - 2, z) != null && GetNodeFromIndex(x, y - 1, z) == null)
        {
            grid[x, y - 2, z].walkable = true;
        }

        Debug.Log($"Block removed at {position}");

    }







    public Node GetNodeFromIndex(int x, int y, int z)
    {
        if (x < 0 || x >= grid.GetLength(0) || y < 0 || y >= grid.GetLength(1) || z < 0 || z >= grid.GetLength(2))
        {
            return null;
        }
        return grid[x, y, z];
    }

    public Node GetNodeFromVector(Vector3 position)
    {
        int x = Mathf.FloorToInt(position.x - gridPosition.x);
        int y = Mathf.FloorToInt(position.y - gridPosition.y);
        int z = Mathf.FloorToInt(position.z - gridPosition.z);


        if (y < 0 || y >= 20)
            return null;

        return GetNodeFromIndex(x, y, z);
    }


    #region A* Pathfinding

    public List<Node> FindPath(Node startNode, Node targetNode)
    {
        List<Node> openList = new List<Node>();
        List<Node> closedList = new List<Node>();

        int maxIterations = 200;
        int currentIteration = 0;

        openList.Add(startNode);

        while (openList.Count > 0 && currentIteration != maxIterations)
        {

            Node currentNode = openList[0];
            for (int i = 1; i < openList.Count; i++)
            {
                if (openList[i].fCost < currentNode.fCost || (openList[i].fCost == currentNode.fCost && openList[i].hCost < currentNode.hCost))
                {
                    currentNode = openList[i];
                }
            }

            // Переносим текущий узел в закрытый список
            openList.Remove(currentNode);
            closedList.Add(currentNode);



            // Если нашли путь
            if (currentNode == targetNode)
            {
                List<Node> path = RetracePath(startNode, targetNode);
                return path;
            }

            // Получаем соседей
            Node[] neighbours = GetNeigbours(currentNode);

            foreach (Node neighbour in neighbours)
            {
                if (neighbour == null || closedList.Contains(neighbour) || !neighbour.walkable)
                    continue;

                int newGCost = currentNode.gCost + GetDistance(currentNode, neighbour);

                // Дебаг: Проверяем добавление соседа

                if (newGCost < neighbour.gCost || !openList.Contains(neighbour))
                {
                    neighbour.gCost = newGCost;
                    neighbour.hCost = GetDistance(neighbour, targetNode);
                    neighbour.parent = currentNode;

                    // Если сосед еще не в открытом списке, добавляем его
                    if (!openList.Contains(neighbour))
                        openList.Add(neighbour);
                }
            }
            currentIteration++;
        }

        return null;  // Если путь не найден
    }

    private List<Node> RetracePath(Node startNode, Node endNode)
    {
        List<Node> path = new List<Node>();
        Node currentNode = endNode;

        while (currentNode != startNode)
        {
            path.Add(currentNode);
            currentNode = currentNode.parent;

        }
        path.Reverse();
        return path;
    }

    public Node[] GetNeigbours(Node node)
    {
        Vector3Int[] directions = {
        new Vector3Int(1, 0, 0),
        new Vector3Int(-1, 0, 0),
        new Vector3Int(0, 0, 1),
        new Vector3Int(0, 0, -1),
        new Vector3Int(0, 1, 0),
        new Vector3Int(0, -1, 0),
        new Vector3Int(1, 1, 0),
        new Vector3Int(-1, 1, 0),
        new Vector3Int(1, -1, 0),
        new Vector3Int(-1, -1, 0),
        new Vector3Int(0, 1, 1),
        new Vector3Int(0, 1, -1),
        new Vector3Int(0, -1, 1),
        new Vector3Int(0, -1, -1),

        new Vector3Int(1, 0, 1),
        new Vector3Int(-1, 0, -1),
        new Vector3Int(1, 0, -1),
        new Vector3Int(-1, 0, 1)
    };

        List<Node> neighbours = new List<Node>();

        foreach (Vector3Int direction in directions)
        {
            Node neighbour;

            if (Mathf.Abs(direction.x) == 1 && Mathf.Abs(direction.z) == 1)
            {
                neighbour = CheckDiagonalNeighbours(node, direction);

            }
            else
            {
                neighbour = GetNodeFromIndex(node.gridX + direction.x,
                                           node.gridY + direction.y,
                                           node.gridZ + direction.z);
            }

            if (neighbour != null && neighbour.walkable)
            {
                neighbours.Add(neighbour);
            }
        }

        return neighbours.ToArray();
    }

    private Node CheckDiagonalNeighbours(Node node, Vector3Int direction)
    {


        Node targetNode = GetNodeFromIndex(node.gridX + direction.x,
                                         node.gridY + direction.y,
                                         node.gridZ + direction.z);

        if (targetNode == null || !targetNode.walkable)
            return null;

        Node horizontalNode = GetNodeFromIndex(node.gridX + direction.x,
                                             node.gridY,
                                             node.gridZ);
        Node verticalNode = GetNodeFromIndex(node.gridX,
                                           node.gridY,
                                           node.gridZ + direction.z);

        if (horizontalNode == null || !horizontalNode.walkable ||
            verticalNode == null || !verticalNode.walkable)
        {
            return null;
        }

        return targetNode;
    }

    private int GetDistance(Node a, Node b)
    {
        int dstX = Mathf.Abs(a.gridX - b.gridX);
        int dstY = Mathf.Abs(a.gridY - b.gridY);
        int dstZ = Mathf.Abs(a.gridZ - b.gridZ);

        return dstX + dstY + dstZ; // Манхэттенская дистанция
    }

    public bool IsPositionInGrid(Vector3 position)
    {
        if (grid == null)
            return false;

        int x = Mathf.FloorToInt(position.x - gridPosition.x);
        int y = Mathf.FloorToInt(position.y - gridPosition.y); // gridPosition.y is 40
        int z = Mathf.FloorToInt(position.z - gridPosition.z);

        return x >= 0 && x < grid.GetLength(0) &&
               y >= 0 && y < 20 && // Only 20 height levels (40-60)
               z >= 0 && z < grid.GetLength(2);
    }

    public void SetNodeByPosition(bool walkable, Vector3 position)
    {

    }


    #endregion


    #region Debug

    [ContextMenu("ShowGrid")]
    public void ShowGrid()
    {
        if (grid == null)
            return;

        for (int x = 0; x < grid.GetLength(0); x++)
        {
            for (int y = 0; y < grid.GetLength(1); y++)
            {
                for (int z = 0; z < grid.GetLength(2); z++)
                {
                    Node node = grid[x, y, z];
                    if (node != null && node.walkable)
                    {
                        Vector3 worldPos = gridPosition + new Vector3(x + 0.5f, y + 1f, z + 0.5f);
                        Debug.DrawLine(worldPos, worldPos + Vector3.up * 0.5f, Color.green, 100f);
                    }
                }
            }
        }
    }
    public void ShowPath(List<Node> path)
    {
        foreach (Node node in path)
        {
            Vector3 worldPos = node.worldPosition + new Vector3(0.5f, 1f, 0.5f);
            Debug.DrawLine(worldPos, worldPos + Vector3.up * 0.5f, Color.red, 100f);
        }
    }

    public void ShowPathFromVectors(Vector3[] path)
    {
        foreach (Vector3 node in path)
        {
            Debug.DrawLine(node, node + Vector3.up * 0.5f, Color.red, 10f);
        }
    }



    [ContextMenu("Visualize Walkable Nodes")]
    public void StartVisualizeWalkable()
    {
        StartCoroutine(VisualizeWalkableNodes());
    }

    private IEnumerator VisualizeWalkableNodes()
    {
        float delay = 0.01f; // задержка между блоками
        float duration = 1f;  // сколько держать линию

        for (int x = 0; x < grid.GetLength(0); x++)
        {
            for (int y = 0; y < grid.GetLength(1); y++)
            {
                for (int z = 0; z < grid.GetLength(2); z++)
                {
                    Node node = grid[x, y, z];
                    if (node != null && node.walkable)
                    {
                        Vector3 pos = node.worldPosition + Vector3.up * 0.1f;
                        Debug.DrawLine(pos, pos + Vector3.up * 0.5f, Color.cyan, duration);
                        yield return new WaitForSeconds(delay);
                    }
                }
            }
        }
    }


    [ContextMenu("Show Node")]

    public void ShowNode()
    {
        Node currentNode = GetNodeFromVector(transform.position - new Vector3(0, 1, 0));
        Debug.Log($"x{currentNode.gridX}y{currentNode.gridY}z{currentNode.gridZ}");
        if (currentNode != null && currentNode.walkable)
        {
            Vector3 worldPos = currentNode.worldPosition + Vector3.up;
            Debug.DrawLine(worldPos, worldPos + Vector3.up * 0.5f, Color.red, 100f);
        }
        currentNode = GetNodeFromVector(target.position - new Vector3(0, 1, 0));
        Debug.Log($"x{currentNode.gridX}y{currentNode.gridY}z{currentNode.gridZ}");

        if (currentNode != null && currentNode.walkable)
        {
            Vector3 worldPos = currentNode.worldPosition + Vector3.up;
            Debug.DrawLine(worldPos, worldPos + Vector3.up * 0.5f, Color.green, 100f);
        }
    }
    #endregion 
}
