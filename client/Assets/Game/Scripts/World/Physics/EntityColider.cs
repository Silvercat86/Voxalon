using System.Collections.Generic;
using UnityEngine;

public class PhysicsColider
{
    private readonly Transform _transform;
    private readonly World _world;
    private readonly float _playerWidth;
    private readonly float _playerHeight;
    private readonly float _gravity;
    private readonly float _walkSpeed;
    private readonly float _sprintSpeed;
    private readonly float _jumpForce;
    private readonly float _flySpeed = 10f;         
    private readonly float _flySprintSpeed = 20f;    

    public Vector3 _velocity;
    private float _horizontal;
    private float _vertical;

    private HashSet<Vector3Int> _ignoredCollisionBlocks = new HashSet<Vector3Int>();
    private bool _isGrounded;
    private bool _isFlying;                           // Режим полёта
    private bool _spectatorMode;
    private bool _isSprinting;

    private Bounds _playerBounds => new Bounds(_transform.position + new Vector3(0, _playerHeight / 2f, 0),
        new Vector3(_playerWidth * 2f, _playerHeight, _playerWidth * 2f));

    public bool useGravity = true;

    // Поля для движения
    private Vector3 _externalVelocity;
    private Vector3 _inputVelocity;
    private float _lastGroundSpeed;
    private bool _jumpRequest;
    private float _flyUpDown;                         // Вертикальное управление в полёте (-1 = вниз, 1 = вверх)

    public PhysicsColider(Transform playerTransform, World world, float playerWidth, float playerHeight,
        float gravity, float jumpForce, float walkSpeed, float sprintSpeed)
    {
        _transform = playerTransform;
        _world = world;
        _playerWidth = playerWidth;
        _playerHeight = playerHeight;
        // Zero was used in the scene while this motor historically applied -32
        // internally. Keep that default safe for scenes that still serialize zero.
        _gravity = gravity < -.001f ? gravity : -32f;
        _jumpForce = Mathf.Max(.1f, jumpForce);
        _walkSpeed = Mathf.Max(.1f, walkSpeed);
        _sprintSpeed = Mathf.Max(_walkSpeed, sprintSpeed);
    }

    public void NullForces()
    {
        _externalVelocity = Vector3.zero;
        _inputVelocity = Vector3.zero;
        _velocity = Vector3.zero;
        _horizontal = 0f;
        _vertical = 0f;
        _lastGroundSpeed = 0f;
    }

    /// <summary>
    /// Включить/выключить режим полёта (креатив)
    /// </summary>
    public void ToggleFlyMode()
    {
        _isFlying = !_isFlying;

        if (_isFlying)
        {
            // При входе в полёт сбрасываем вертикальную скорость и импульсы
            _externalVelocity = Vector3.zero;
            _isGrounded = false;
        }
    }

    /// <summary>
    /// Установить режим полёта принудительно
    /// </summary>
    public void SetFlyMode(bool flying)
    {
        _isFlying = flying;
        if (_isFlying)
        {
            _externalVelocity = Vector3.zero;
            _isGrounded = false;
        }
    }

    public bool IsSpectatorMode => _spectatorMode;

    public void SetSpectatorMode(bool enabled)
    {
        if (_spectatorMode == enabled) return;
        _spectatorMode = enabled;
        NullForces();
        _jumpRequest = false;
        SetFlyMode(enabled);
    }

    public bool IsFlying() => _isFlying;
    public bool IsGrounded() => _isGrounded;
    public void SetSprinting(bool value) => _isSprinting = value;

    public void CalculateVelocity(float horizontal, float vertical, float flyUpDown = 0f)
    {
        _horizontal = horizontal;
        _vertical = vertical;
        _flyUpDown = Mathf.Clamp(flyUpDown, -1f, 1f);

        if (_isFlying)
        {
            CalculateFlyVelocity();
        }
        else
        {
            CalculateWalkVelocity();
        }
    }

    private void CalculateFlyVelocity()
    {
        // В полёте: движение в любом направлении без гравитации

        float moveSpeed = _isSprinting ? _flySprintSpeed : _flySpeed;
        // Creative flight follows the player's yaw; camera pitch only changes the view.
        Quaternion yaw = Quaternion.Euler(0f, _transform.eulerAngles.y, 0f);
        Vector3 horizontalMovement = yaw * new Vector3(_horizontal, 0f, _vertical);
        if (horizontalMovement.sqrMagnitude > 1f)
            horizontalMovement.Normalize();
        horizontalMovement *= moveSpeed;

        // Вертикальное движение (вверх/вниз)
        Vector3 verticalMovement = Vector3.up * _flyUpDown * moveSpeed;

        // Суммируем и применяем сразу (без коллизий по вертикали в полёте)
        _inputVelocity = horizontalMovement + verticalMovement;

        // В полёте коллизии обрабатываем, но гравитации нет
        Vector3 velocity = _inputVelocity * Time.fixedDeltaTime;

        // Упрощённая обработка коллизий (только боковые, без падения)
        velocity = HandleFlyCollisions(velocity);

        _velocity = velocity;

        // В полёте всегда не на земле
        _isGrounded = false;
        _externalVelocity = Vector3.zero;
    }

    private void CalculateWalkVelocity()
    {
        // === 1. Гравитация ===
        if (_isGrounded && _externalVelocity.y < 0)
            _externalVelocity.y = 0f;

        if (useGravity)
            _externalVelocity.y += _gravity * Time.fixedDeltaTime;

        // === 2. Прыжок ===
        if (_jumpRequest && _isGrounded)
        {
            _externalVelocity.y = _jumpForce;
            _isGrounded = false;
            _jumpRequest = false;
        }

        // === 3. Скорость от ввода ===
        float moveSpeed = _isSprinting ? _sprintSpeed : _walkSpeed;

        if (_isGrounded)
            _lastGroundSpeed = moveSpeed;
        else
            moveSpeed = _lastGroundSpeed;

        Transform t = _transform;
        _inputVelocity = (t.forward * _vertical) + (t.right * _horizontal);
        if (_inputVelocity.sqrMagnitude > 1f)
            _inputVelocity.Normalize();
        _inputVelocity *= moveSpeed;

        // === 4. Суммирование ===
        Vector3 velocity = _inputVelocity * Time.fixedDeltaTime + _externalVelocity * Time.fixedDeltaTime;

        // === 5. Затухание ===
        if (_isGrounded)
        {
            _externalVelocity.x *= 0.91f;
            _externalVelocity.z *= 0.91f;
        }
        else
        {
            _externalVelocity.x *= 0.98f;
            _externalVelocity.z *= 0.98f;
        }

        // === 6. Коллизии ===
        velocity = HandleCollisions(velocity);
        _velocity = velocity;
    }

    /// <summary>
    /// Обработка коллизий в режиме полёта (только стены, без гравитации)
    /// </summary>
    private Vector3 HandleFlyCollisions(Vector3 vel)
    {
        return vel;
    }

    private Vector3 HandleCollisions(Vector3 vel)
    {
        Vector3 horizontalMove = new Vector3(vel.x, 0f, vel.z);
        if (horizontalMove.sqrMagnitude > .000001f && TryStepUp(horizontalMove, out float stepHeight))
        {
            // The move remains part of this physics tick; only its vertical part is
            // raised to meet the surface. No direct transform teleport is used.
            vel.y = Mathf.Max(vel.y, stepHeight + .001f);
            _externalVelocity.y = 0f;
        }
        else
        {
            if (vel.z > 0 && Front) vel.z = 0;
            else if (vel.z < 0 && Back) vel.z = 0;

            if (vel.x > 0 && Right) vel.x = 0;
            else if (vel.x < 0 && Left) vel.x = 0;
        }

        if (vel.y < 0)
            vel.y = CheckDownSpeed(vel.y);
        if (vel.y > 0)
            vel.y = CheckUpSpeed(vel.y);

        return vel;
    }

    private float CheckDownSpeed(float downSpeed)
    {
        _isGrounded = false;
        Bounds currentBounds = _playerBounds;
        Vector3 moveVec = new Vector3(0, downSpeed, 0);
        Bounds newBounds = new Bounds(currentBounds.center + moveVec, currentBounds.size);
        Vector3 min = newBounds.min;
        Vector3 max = newBounds.max;

        Chunk chunk = _world.GetChunkFromVector3(_playerBounds.center);

        if (chunk != null && !chunk.IsVoxelMapPopulated)
        {
            _isGrounded = true;
            _externalVelocity.y = 0f;
            return 0f;
        }
        if (chunk == null && _world.IsVoxelInWorld(_playerBounds.center))
        {
            ChunkCoord coord = _world.GetChunkCoordFromVector3(_playerBounds.center);
            if (_world.IsChunkInWorld(coord.x, coord.z))
            {
                _isGrounded = true;
                _externalVelocity.y = 0f;
                return 0f;
            }
        }

        for (int x = Mathf.FloorToInt(min.x); x <= Mathf.FloorToInt(max.x); x++)
            for (int y = Mathf.FloorToInt(min.y); y <= Mathf.FloorToInt(max.y); y++)
                for (int z = Mathf.FloorToInt(min.z); z <= Mathf.FloorToInt(max.z); z++)
                {
                    Vector3Int blockPos = new Vector3Int(x, y, z);
                    if (!_world.IsVoxelInWorld(blockPos)) continue;

                    ushort block = _world.GetVoxel(blockPos);
                    byte blockID = VoxelUtils.GetBlockID(block);
                    byte blockState = VoxelUtils.GetBlockState(block);

                    if (blockID == 0) continue;
                    if (BlockRegistry.Types.TryGetValue((Items)blockID, out BlockType type))
                    {
                        Bounds blockBounds = type.GetCollisionBounds(blockState);
                        Bounds worldBlockBounds = new Bounds(blockPos + blockBounds.center, blockBounds.size);
                        if (_ignoredCollisionBlocks.Contains(blockPos)) continue;
                        if (!type.HasPhysics(blockState)) continue;

                        if (newBounds.Intersects(worldBlockBounds))
                        {
                            _isGrounded = true;
                            _externalVelocity.y = 0f;
                            return 0f;
                        }
                    }
                }
        return downSpeed;
    }

    private float CheckUpSpeed(float upSpeed)
    {
        if (upSpeed <= 0) return upSpeed;

        Bounds playerBounds = new Bounds(
            _transform.position + new Vector3(0, _playerHeight / 2f + upSpeed, 0),
            new Vector3(_playerWidth * 2f, _playerHeight, _playerWidth * 2f)
        );

        Vector3 min = playerBounds.min;
        Vector3 max = playerBounds.max;

        for (int x = Mathf.FloorToInt(min.x); x <= Mathf.FloorToInt(max.x); x++)
            for (int y = Mathf.FloorToInt(min.y); y <= Mathf.FloorToInt(max.y); y++)
                for (int z = Mathf.FloorToInt(min.z); z <= Mathf.FloorToInt(max.z); z++)
                {
                    Vector3Int blockPos = new Vector3Int(x, y, z);
                    if (!_world.IsVoxelInWorld(blockPos)) continue;

                    ushort block = _world.GetVoxel(blockPos);
                    byte blockID = VoxelUtils.GetBlockID(block);
                    byte blockState = VoxelUtils.GetBlockState(block);

                    if (blockID == 0 || !BlockRegistry.Types.TryGetValue((Items)blockID, out var type)) continue;
                    if (!type.HasPhysics(blockState)) continue;

                    Bounds blockBounds = type.GetCollisionBounds(blockState);
                    blockBounds.center += blockPos;

                    if (_ignoredCollisionBlocks.Contains(blockPos)) continue;
                    if (!type.HasPhysics(blockState)) continue;

                    if (playerBounds.Intersects(blockBounds))
                    {
                        _externalVelocity.y = 0f;
                        return 0f;
                    }
                }
        return upSpeed;
    }

    public bool Front => CheckSide(Vector3.forward);
    public bool Back => CheckSide(Vector3.back);
    public bool Left => CheckSide(Vector3.left);
    public bool Right => CheckSide(Vector3.right);
    public bool HeadHit => CheckSide(Vector3.up);    // Для полёта
    public bool FeetHit => CheckSide(Vector3.down);  // Для полёта

    private bool CheckSide(Vector3 direction)
    {
        Bounds playerBounds = new Bounds(
            _transform.position + new Vector3(0, _playerHeight / 2f, 0),
            new Vector3(_playerWidth * 2f, _playerHeight, _playerWidth * 2f)
        );

        Vector3 offset = direction.normalized * _playerWidth;
        Bounds movedBounds = new Bounds(playerBounds.center + offset, playerBounds.size);

        Vector3 min = movedBounds.min;
        Vector3 max = movedBounds.max;

        for (int x = Mathf.FloorToInt(min.x); x <= Mathf.FloorToInt(max.x); x++)
            for (int y = Mathf.FloorToInt(min.y); y <= Mathf.FloorToInt(max.y); y++)
                for (int z = Mathf.FloorToInt(min.z); z <= Mathf.FloorToInt(max.z); z++)
                {
                    Vector3Int blockPos = new Vector3Int(x, y, z);
                    if (!_world.IsVoxelInWorld(blockPos)) continue;

                    ushort block = _world.GetVoxel(blockPos);
                    byte id = VoxelUtils.GetBlockID(block);
                    byte state = VoxelUtils.GetBlockState(block);

                    if (id == 0 || !BlockRegistry.Types.TryGetValue((Items)id, out var type)) continue;
                    if (!type.HasPhysics(state)) continue;

                    Bounds blockBounds = type.GetCollisionBounds(state);
                    blockBounds.center += blockPos;

                    if (_ignoredCollisionBlocks.Contains(blockPos)) continue;
                    if (movedBounds.Intersects(blockBounds))
                        return true;
                }
        return false;
    }

    /// <summary>
    /// Moves onto an occupied surface no higher than a half block. Both the obstacle
    /// and destination clearance are resolved through the same voxel bounds used by
    /// normal collision, so slabs and future stair-shaped bounds behave identically.
    /// </summary>
    private bool TryStepUp(Vector3 horizontalMove, out float stepHeight)
    {
        stepHeight = 0f;
        if (!_isGrounded || _isFlying || !TryGetObstacleHeight(horizontalMove, out stepHeight) ||
            stepHeight < .01f || stepHeight > .5f) return false;

        Bounds destination = _playerBounds;
        destination.center += horizontalMove + Vector3.up * (stepHeight + .001f);
        return !IntersectsSolid(destination);
    }

    /// <summary>Requests a regular jump only when the actual movement path is blocked
    /// by a surface the current jump force can clear. It never uses camera raycasts.</summary>
    public bool TryRequestAutoJump(Vector3 movementDirection, float lookAhead, float minimumSpeed = .1f)
    {
        if (!_isGrounded || _isFlying || _jumpRequest) return false;
        movementDirection.y = 0f;
        float inputMagnitude = movementDirection.magnitude;
        if (inputMagnitude < .01f) return false;
        movementDirection /= inputMagnitude;
        float speed = (_isSprinting ? _sprintSpeed : _walkSpeed) * Mathf.Min(1f, inputMagnitude);
        if (speed < minimumSpeed) return false;

        float distance = Mathf.Clamp(lookAhead, _playerWidth * 2f, Mathf.Max(.5f, speed * .2f));
        if (!TryGetObstacleHeight(movementDirection * distance, out float height) || height <= .5f) return false;

        float maximumJumpHeight = _jumpForce * _jumpForce / (2f * Mathf.Abs(_gravity));
        if (height > maximumJumpHeight - .05f) return false;
        Bounds landing = _playerBounds;
        landing.center += movementDirection * distance + Vector3.up * (height + .001f);
        if (IntersectsSolid(landing)) return false;

        Jump();
        return _jumpRequest;
    }

    private bool TryGetObstacleHeight(Vector3 horizontalMove, out float height)
    {
        height = 0f;
        Bounds target = _playerBounds;
        target.center += new Vector3(horizontalMove.x, 0f, horizontalMove.z);
        bool found = false;
        foreach (Bounds obstacle in SolidBoundsIntersecting(target))
        {
            float candidateHeight = obstacle.max.y - _playerBounds.min.y;
            // A block supporting the player can touch this bound because of
            // floating-point precision. It does not need to be climbed.
            if (candidateHeight <= .001f) continue;

            height = Mathf.Max(height, candidateHeight);
            found = true;
        }
        return found;
    }

    private bool IntersectsSolid(Bounds target)
    {
        foreach (Bounds unused in SolidBoundsIntersecting(target)) return true;
        return false;
    }

    private IEnumerable<Bounds> SolidBoundsIntersecting(Bounds target)
    {
        Vector3 min = target.min;
        Vector3 max = target.max;
        for (int x = Mathf.FloorToInt(min.x); x <= Mathf.FloorToInt(max.x); x++)
            for (int y = Mathf.FloorToInt(min.y); y <= Mathf.FloorToInt(max.y); y++)
                for (int z = Mathf.FloorToInt(min.z); z <= Mathf.FloorToInt(max.z); z++)
                {
                    Vector3Int position = new Vector3Int(x, y, z);
                    if (!_world.IsVoxelInWorld(position) || _ignoredCollisionBlocks.Contains(position)) continue;
                    ushort voxel = _world.GetVoxel(position);
                    byte id = VoxelUtils.GetBlockID(voxel);
                    byte state = VoxelUtils.GetBlockState(voxel);
                    if (id == 0 || !BlockRegistry.Types.TryGetValue((Items)id, out BlockType type) ||
                        !type.HasPhysics(state)) continue;
                    Bounds bounds = type.GetCollisionBounds(state);
                    bounds.center += position;
                    if (target.Intersects(bounds)) yield return bounds;
                }
    }

    public void Jump()
    {
        if (_isFlying)
        {
            // В полёте прыжок ничего не делает (можно настроить ускорение вверх)
            // Или можно сделать ToggleFlyMode() если нужно
            return;
        }

        if (_isGrounded)
            _jumpRequest = true;
    }

    public void UpdateIgnoredColliders()
    {
        Vector3 min = _playerBounds.min;
        Vector3 max = _playerBounds.max;

        var stillInside = new HashSet<Vector3Int>();

        for (int x = Mathf.FloorToInt(min.x); x <= Mathf.FloorToInt(max.x); x++)
            for (int y = Mathf.FloorToInt(min.y); y <= Mathf.FloorToInt(max.y); y++)
                for (int z = Mathf.FloorToInt(min.z); z <= Mathf.FloorToInt(max.z); z++)
                {
                    Vector3Int blockPos = new Vector3Int(x, y, z);
                    if (!_world.IsVoxelInWorld(blockPos)) continue;

                    ushort block = _world.GetVoxel(blockPos);
                    byte id = VoxelUtils.GetBlockID(block);
                    byte state = VoxelUtils.GetBlockState(block);

                    if (id == 0 || !BlockRegistry.Types.TryGetValue((Items)id, out var type)) continue;
                    if (!type.HasPhysics(state)) continue;

                    Bounds bounds = type.GetCollisionBounds(state);
                    bounds.center += blockPos;

                    if (_playerBounds.Intersects(bounds))
                        stillInside.Add(blockPos);
                }

        _ignoredCollisionBlocks = stillInside;
    }

    public void AddImpulse(Vector3 dir, float power)
    {
        if (_isFlying) return; // В полёте импульсы не действуют

        _externalVelocity += dir * power;
        _isGrounded = false;
        _jumpRequest = false;
    }
}
