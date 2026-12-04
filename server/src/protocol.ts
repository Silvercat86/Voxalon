import { encodeItemComponents } from "./item-tag-codec";
import type { CompoundTag } from "./item-tags";
import type { InventorySnapshotData } from "./player-inventory";

export const PROTOCOL_VERSION = 1;
export const BINARY_MAGIC = 0xb7;
export const BINARY_HEADER_SIZE = 8;

export enum BinaryOpcode {
  Ping = 1,
  Pong = 2,
  PlayerTransform = 10,
  PlayerState = 11,
  PlayerDespawn = 12,
  PlayerStateBatch = 13,
  BlockChanged = 20,
  ChunkSnapshot = 21,
  StartBreaking = 22,
  CancelBreaking = 23,
  CompleteBreaking = 24,
  PlaceBlock = 25,
  ChunkRequest = 26,
  ChunkRelease = 27,
  BlockChangedBatch = 28,
  SelectHotbarSlot = 29,
  ContainerSlotChanged = 30,
  ContainerMove = 31,
  ContainerSnapshot = 32,
  AttackEntity = 33,
  EntityDamaged = 34,
  EntityRespawned = 35,
  EntityEquipment = 36,
  DropSpawned = 37,
  DropDespawned = 38,
  DropSelectedItem = 39,
  AuthoritativePosition = 40,
  EntityHealth = 41,
  StartEating = 42,
  CancelEating = 43,
  CompleteEating = 44,
  SaturationState = 45,
  UseDynamite = 46,
  DropMotionBatch = 47,
  DropChangeBatch = 48,
  DropPickedUp = 49,
}

export function createEntityEquipmentPacket(sequence: number, entityId: number, equipment: readonly { itemId: number }[], heldItemId = 0,
  glintFlags?: number): Buffer {
  const packet = createBinaryPacket(BinaryOpcode.EntityEquipment, sequence, glintFlags === undefined ? 14 : 15);
  packet.writeUInt32LE(entityId, BINARY_HEADER_SIZE);
  for (let slot = 0; slot < 4; slot++)
    packet.writeUInt16LE(equipment[slot]?.itemId ?? 0, BINARY_HEADER_SIZE + 4 + slot * 2);
  packet.writeUInt16LE(heldItemId, BINARY_HEADER_SIZE + 12);
  if (glintFlags !== undefined) packet.writeUInt8(glintFlags & 0x1f, BINARY_HEADER_SIZE + 14);
  return packet;
}

export interface BinaryHeader {
  version: number;
  opcode: BinaryOpcode;
  flags: number;
  sequence: number;
}

export interface JsonEnvelope<T = unknown> {
  v: number;
  type: string;
  requestId?: number;
  payload?: T;
}

export interface JoinPayload {
  guestPlayerId?: string;
  guestToken?: string;
  sessionTicket?: string;
  capabilities?: string[];
  clientBuild?: string;
  platform?: string;
  deviceType?: string;
  language?: string;
}

export interface WelcomePayload {
  sessionId: string;
  playerId: string;
  nickname?: string;
  guestToken?: string;
  entityId: number;
  serverTime: number;
  capabilities: string[];
  requirements: string[];
}

export const SERVER_CAPABILITIES = [
  "world-actions-v1",
  "inventory-actions-v1",
  "chunk-streaming-v1",
  "combat-v1",
  "crafting-v1",
  "container-sessions-v1",
  "furnace-v1",
  "authoritative-position-v1",
  "authoritative-health-v1",
  "food-saturation-v1",
  "doors-v1",
  "dynamite-v1",
  "server-ui-v1",
  "primitive-ui-v1",
  "primitive-ui-v2",
  "primitive-ui-v3",
  "primitive-ui-v4",
  "primitive-ui-v5",
  "primitive-ui-v6",
  "primitive-ui-v7",
  "primitive-ui-v8",
  "server-ui-patch-v1",
  "equipment-glint-v1",
  "drop-motion-v1",
  "drop-change-batch-v1",
  "online-ads-v1",
  "world-displays-v1",
] as const;

// Container sessions are additive: older clients can still join and simply do not request them.
export const CLIENT_REQUIREMENTS = [
  "world-actions-v1",
  "inventory-actions-v1",
  "chunk-streaming-v1",
  "combat-v1",
  "crafting-v1",
  "furnace-v1",
  "authoritative-health-v1",
  "food-saturation-v1",
  "doors-v1",
  "dynamite-v1",
  "server-ui-v1",
] as const;

export const PLAYER_TRANSFORM_PAYLOAD_SIZE = 37;
export const PLAYER_STATE_PAYLOAD_SIZE = 41;
export const PLAYER_DESPAWN_PAYLOAD_SIZE = 4;
export const BLOCK_POSITION_PAYLOAD_SIZE = 12;
export const BLOCK_CHANGED_PAYLOAD_SIZE = 14;
export const CHUNK_REQUEST_PAYLOAD_SIZE = 12;
export const CHUNK_SNAPSHOT_HEADER_SIZE = 20;
export const CONTAINER_SLOT_CHANGED_BASE_PAYLOAD_SIZE = 19;
export const CONTAINER_MOVE_PAYLOAD_SIZE = 25;
export const ATTACK_ENTITY_PAYLOAD_SIZE = 4;
export const ENTITY_DAMAGED_PAYLOAD_SIZE = 23;
export const ENTITY_HEALTH_PAYLOAD_SIZE = 6;
export const FOOD_USE_PAYLOAD_SIZE = 2;
export const SATURATION_STATE_PAYLOAD_SIZE = 8;
export const AUTHORITATIVE_POSITION_PAYLOAD_SIZE = 16;
export const DROP_SPAWNED_PAYLOAD_SIZE = 20;

export function createDropSpawnedPacket(sequence: number, drop: { id: number; itemId: number; count: number;
    x: number; y: number; z: number; vx?: number; vy?: number; vz?: number; resting?: boolean }, motion = false): Buffer {
  const packet = createBinaryPacket(BinaryOpcode.DropSpawned, sequence, DROP_SPAWNED_PAYLOAD_SIZE + (motion ? 13 : 0));
  packet.writeUInt32LE(drop.id, BINARY_HEADER_SIZE); packet.writeUInt16LE(drop.itemId, BINARY_HEADER_SIZE + 4);
  packet.writeUInt16LE(drop.count, BINARY_HEADER_SIZE + 6); packet.writeFloatLE(drop.x, BINARY_HEADER_SIZE + 8);
  packet.writeFloatLE(drop.y, BINARY_HEADER_SIZE + 12); packet.writeFloatLE(drop.z, BINARY_HEADER_SIZE + 16);
  if (motion) {
    packet.writeFloatLE(drop.vx ?? 0, BINARY_HEADER_SIZE + 20);
    packet.writeFloatLE(drop.vy ?? 0, BINARY_HEADER_SIZE + 24);
    packet.writeFloatLE(drop.vz ?? 0, BINARY_HEADER_SIZE + 28);
    packet.writeUInt8(drop.resting ? 1 : 0, BINARY_HEADER_SIZE + 32);
  }
  return packet;
}

export function createDropMotionBatchPacket(sequence: number, drops: readonly { id: number;
    x: number; y: number; z: number; vx?: number; vy?: number; vz?: number; resting?: boolean }[]): Buffer {
  const packet = createBinaryPacket(BinaryOpcode.DropMotionBatch, sequence, 2 + drops.length * 29);
  packet.writeUInt16LE(drops.length, BINARY_HEADER_SIZE);
  drops.forEach((drop, index) => {
    const at = BINARY_HEADER_SIZE + 2 + index * 29;
    packet.writeUInt32LE(drop.id, at);
    packet.writeFloatLE(drop.x, at + 4); packet.writeFloatLE(drop.y, at + 8);
    packet.writeFloatLE(drop.z, at + 12); packet.writeFloatLE(drop.vx ?? 0, at + 16);
    packet.writeFloatLE(drop.vy ?? 0, at + 20); packet.writeFloatLE(drop.vz ?? 0, at + 24);
    packet.writeUInt8(drop.resting ? 1 : 0, at + 28);
  });
  return packet;
}

export function createDropDespawnedPacket(sequence: number, id: number): Buffer {
  const packet = createBinaryPacket(BinaryOpcode.DropDespawned, sequence, 4);
  packet.writeUInt32LE(id, BINARY_HEADER_SIZE); return packet;
}

export function createDropPickedUpPacket(sequence: number, pickerEntityId: number,
  position: { x: number; y: number; z: number }): Buffer {
  const packet = createBinaryPacket(BinaryOpcode.DropPickedUp, sequence, 16);
  packet.writeUInt32LE(pickerEntityId, BINARY_HEADER_SIZE);
  packet.writeFloatLE(position.x, BINARY_HEADER_SIZE + 4);
  packet.writeFloatLE(position.y, BINARY_HEADER_SIZE + 8);
  packet.writeFloatLE(position.z, BINARY_HEADER_SIZE + 12);
  return packet;
}

export type DropChange = { kind: "remove"; id: number } | { kind: "spawn"; drop: {
  id: number; itemId: number; count: number; x: number; y: number; z: number;
  vx?: number; vy?: number; vz?: number; resting?: boolean;
} };

/** Optional batched version of DropSpawned/DropDespawned. Each entry has its
 * own final state, so transient merge updates can be coalesced within a tick. */
export function createDropChangeBatchPacket(sequence: number, changes: readonly DropChange[]): Buffer {
  if (changes.length > 64) throw new RangeError("A drop change batch holds at most 64 entries");
  const payloadSize = 2 + changes.reduce((size, change) => size + (change.kind === "spawn" ? 34 : 5), 0);
  const packet = createBinaryPacket(BinaryOpcode.DropChangeBatch, sequence, payloadSize);
  packet.writeUInt16LE(changes.length, BINARY_HEADER_SIZE);
  let at = BINARY_HEADER_SIZE + 2;
  for (const change of changes) {
    packet.writeUInt8(change.kind === "spawn" ? 1 : 0, at++);
    const drop = change.kind === "spawn" ? change.drop : undefined;
    packet.writeUInt32LE(drop?.id ?? (change.kind === "remove" ? change.id : 0), at); at += 4;
    if (drop === undefined) continue;
    packet.writeUInt16LE(drop.itemId, at); at += 2;
    packet.writeUInt16LE(drop.count, at); at += 2;
    packet.writeFloatLE(drop.x, at); at += 4;
    packet.writeFloatLE(drop.y, at); at += 4;
    packet.writeFloatLE(drop.z, at); at += 4;
    packet.writeFloatLE(drop.vx ?? 0, at); at += 4;
    packet.writeFloatLE(drop.vy ?? 0, at); at += 4;
    packet.writeFloatLE(drop.vz ?? 0, at); at += 4;
    packet.writeUInt8(drop.resting ? 1 : 0, at++);
  }
  return packet;
}

export function readAttackEntity(data: Buffer): number | null {
  return data.length === BINARY_HEADER_SIZE + ATTACK_ENTITY_PAYLOAD_SIZE
    ? data.readUInt32LE(BINARY_HEADER_SIZE) : null;
}

export function createEntityDamagedPacket(sequence: number, attackerId: number, targetId: number,
  damage: number, remainingHealth: number, knockbackX: number, knockbackY: number, knockbackZ: number): Buffer {
  const packet = createBinaryPacket(BinaryOpcode.EntityDamaged, sequence, ENTITY_DAMAGED_PAYLOAD_SIZE);
  packet.writeUInt32LE(attackerId, BINARY_HEADER_SIZE);
  packet.writeUInt32LE(targetId, BINARY_HEADER_SIZE + 4);
  packet.writeUInt8(damage, BINARY_HEADER_SIZE + 8);
  packet.writeUInt16LE(remainingHealth, BINARY_HEADER_SIZE + 9);
  packet.writeFloatLE(knockbackX, BINARY_HEADER_SIZE + 11);
  packet.writeFloatLE(knockbackY, BINARY_HEADER_SIZE + 15);
  packet.writeFloatLE(knockbackZ, BINARY_HEADER_SIZE + 19);
  return packet;
}

export function createEntityHealthPacket(sequence: number, entityId: number, health: number): Buffer {
  const packet = createBinaryPacket(BinaryOpcode.EntityHealth, sequence, ENTITY_HEALTH_PAYLOAD_SIZE);
  packet.writeUInt32LE(entityId, BINARY_HEADER_SIZE);
  packet.writeUInt16LE(health, BINARY_HEADER_SIZE + 4);
  return packet;
}

export function readFoodUseItem(data: Buffer): number | null {
  return data.length === BINARY_HEADER_SIZE + FOOD_USE_PAYLOAD_SIZE
    ? data.readUInt16LE(BINARY_HEADER_SIZE) : null;
}

export function createSaturationStatePacket(sequence: number, current: number, maximum = 20): Buffer {
  const packet = createBinaryPacket(BinaryOpcode.SaturationState, sequence, SATURATION_STATE_PAYLOAD_SIZE);
  packet.writeFloatLE(current, BINARY_HEADER_SIZE);
  packet.writeFloatLE(maximum, BINARY_HEADER_SIZE + 4);
  return packet;
}

export function createEntityRespawnedPacket(sequence: number, entityId: number, x: number, y: number, z: number,
  health: number): Buffer {
  const packet = createBinaryPacket(BinaryOpcode.EntityRespawned, sequence, 18);
  packet.writeUInt32LE(entityId, BINARY_HEADER_SIZE);
  packet.writeFloatLE(x, BINARY_HEADER_SIZE + 4); packet.writeFloatLE(y, BINARY_HEADER_SIZE + 8);
  packet.writeFloatLE(z, BINARY_HEADER_SIZE + 12); packet.writeUInt16LE(health, BINARY_HEADER_SIZE + 16);
  return packet;
}

/** Sends the owning client the position currently accepted by the server. */
export function createAuthoritativePositionPacket(sequence: number, entityId: number, x: number, y: number, z: number): Buffer {
  const packet = createBinaryPacket(BinaryOpcode.AuthoritativePosition, sequence, AUTHORITATIVE_POSITION_PAYLOAD_SIZE);
  packet.writeUInt32LE(entityId, BINARY_HEADER_SIZE);
  packet.writeFloatLE(x, BINARY_HEADER_SIZE + 4);
  packet.writeFloatLE(y, BINARY_HEADER_SIZE + 8);
  packet.writeFloatLE(z, BINARY_HEADER_SIZE + 12);
  return packet;
}

export interface ContainerSlotAddressData {
  kind: number;
  id: number;
  slot: number;
}

export interface ContainerMoveData {
  source: ContainerSlotAddressData;
  destination: ContainerSlotAddressData;
  count: number;
  sourceRevision: number;
  destinationRevision: number;
  operation: number;
}

export interface BlockPositionData {
  x: number;
  y: number;
  z: number;
}

export interface PlayerTransformData {
  clientTick: number;
  x: number;
  y: number;
  z: number;
  velocityX: number;
  velocityY: number;
  velocityZ: number;
  yaw: number;
  pitch: number;
  flags: number;
}

export function readBinaryHeader(data: Buffer): BinaryHeader | null {
  if (data.length < BINARY_HEADER_SIZE || data[0] !== BINARY_MAGIC) {
    return null;
  }

  return {
    version: data.readUInt8(1),
    opcode: data.readUInt8(2) as BinaryOpcode,
    flags: data.readUInt8(3),
    sequence: data.readUInt32LE(4),
  };
}

export function createBinaryPacket(
  opcode: BinaryOpcode,
  sequence: number,
  payloadLength = 0,
): Buffer {
  const packet = Buffer.allocUnsafe(BINARY_HEADER_SIZE + payloadLength);
  packet.writeUInt8(BINARY_MAGIC, 0);
  packet.writeUInt8(PROTOCOL_VERSION, 1);
  packet.writeUInt8(opcode, 2);
  packet.writeUInt8(0, 3);
  packet.writeUInt32LE(sequence, 4);
  return packet;
}

export function readPlayerTransform(data: Buffer): PlayerTransformData | null {
  if (data.length !== BINARY_HEADER_SIZE + PLAYER_TRANSFORM_PAYLOAD_SIZE) {
    return null;
  }

  let offset = BINARY_HEADER_SIZE;
  const result: PlayerTransformData = {
    clientTick: data.readUInt32LE(offset),
    x: data.readFloatLE(offset + 4),
    y: data.readFloatLE(offset + 8),
    z: data.readFloatLE(offset + 12),
    velocityX: data.readFloatLE(offset + 16),
    velocityY: data.readFloatLE(offset + 20),
    velocityZ: data.readFloatLE(offset + 24),
    yaw: data.readFloatLE(offset + 28),
    pitch: data.readFloatLE(offset + 32),
    flags: data.readUInt8(offset + 36),
  };

  const numbers = [
    result.x, result.y, result.z,
    result.velocityX, result.velocityY, result.velocityZ,
    result.yaw, result.pitch,
  ];
  return numbers.every(Number.isFinite) ? result : null;
}

export function createPlayerStatePacket(
  sequence: number,
  entityId: number,
  transform: PlayerTransformData,
): Buffer {
  const packet = createBinaryPacket(BinaryOpcode.PlayerState, sequence, PLAYER_STATE_PAYLOAD_SIZE);
  writePlayerStatePayload(packet, BINARY_HEADER_SIZE, entityId, transform);
  return packet;
}

function writePlayerStatePayload(
  packet: Buffer,
  offset: number,
  entityId: number,
  transform: PlayerTransformData,
): void {
  packet.writeUInt32LE(entityId, offset);
  offset += 4;
  packet.writeUInt32LE(transform.clientTick, offset);
  packet.writeFloatLE(transform.x, offset + 4);
  packet.writeFloatLE(transform.y, offset + 8);
  packet.writeFloatLE(transform.z, offset + 12);
  packet.writeFloatLE(transform.velocityX, offset + 16);
  packet.writeFloatLE(transform.velocityY, offset + 20);
  packet.writeFloatLE(transform.velocityZ, offset + 24);
  packet.writeFloatLE(transform.yaw, offset + 28);
  packet.writeFloatLE(transform.pitch, offset + 32);
  packet.writeUInt8(transform.flags, offset + 36);
}

export function createPlayerDespawnPacket(sequence: number, entityId: number): Buffer {
  const packet = createBinaryPacket(BinaryOpcode.PlayerDespawn, sequence, PLAYER_DESPAWN_PAYLOAD_SIZE);
  packet.writeUInt32LE(entityId, BINARY_HEADER_SIZE);
  return packet;
}

export function createPlayerStateBatchPacket(
  sequence: number,
  states: Array<{ entityId: number; transform: PlayerTransformData }>,
): Buffer {
  if (states.length > 0xffff) throw new Error("Too many player states");
  const packet = createBinaryPacket(BinaryOpcode.PlayerStateBatch, sequence, 2 + states.length * PLAYER_STATE_PAYLOAD_SIZE);
  packet.writeUInt16LE(states.length, BINARY_HEADER_SIZE);
  let offset = BINARY_HEADER_SIZE + 2;
  for (const state of states) {
    writePlayerStatePayload(packet, offset, state.entityId, state.transform);
    offset += PLAYER_STATE_PAYLOAD_SIZE;
  }
  return packet;
}

export function readBlockPosition(data: Buffer): BlockPositionData | null {
  if (data.length !== BINARY_HEADER_SIZE + BLOCK_POSITION_PAYLOAD_SIZE) {
    return null;
  }

  return {
    x: data.readInt32LE(BINARY_HEADER_SIZE),
    y: data.readInt32LE(BINARY_HEADER_SIZE + 4),
    z: data.readInt32LE(BINARY_HEADER_SIZE + 8),
  };
}

export function createBlockChangedPacket(
  sequence: number,
  position: BlockPositionData,
  voxel: number,
): Buffer {
  const packet = createBinaryPacket(BinaryOpcode.BlockChanged, sequence, BLOCK_CHANGED_PAYLOAD_SIZE);
  packet.writeInt32LE(position.x, BINARY_HEADER_SIZE);
  packet.writeInt32LE(position.y, BINARY_HEADER_SIZE + 4);
  packet.writeInt32LE(position.z, BINARY_HEADER_SIZE + 8);
  packet.writeUInt16LE(voxel, BINARY_HEADER_SIZE + 12);
  return packet;
}

export function createBlockChangedBatchPacket(sequence: number, changes: BlockChangeData[]): Buffer {
  if (changes.length > 0xffff) throw new Error("Too many block changes");
  const packet = createBinaryPacket(
    BinaryOpcode.BlockChangedBatch,
    sequence,
    2 + changes.length * BLOCK_CHANGED_PAYLOAD_SIZE,
  );
  packet.writeUInt16LE(changes.length, BINARY_HEADER_SIZE);
  let offset = BINARY_HEADER_SIZE + 2;
  for (const change of changes) {
    packet.writeInt32LE(change.position.x, offset);
    packet.writeInt32LE(change.position.y, offset + 4);
    packet.writeInt32LE(change.position.z, offset + 8);
    packet.writeUInt16LE(change.voxel, offset + 12);
    offset += BLOCK_CHANGED_PAYLOAD_SIZE;
  }
  return packet;
}

export interface BlockChangeData {
  position: BlockPositionData;
  voxel: number;
}

export interface ChunkPositionData {
  x: number;
  z: number;
  generation: number;
}

export interface EncodedChunkVoxels {
  runCount: number;
  data: Buffer;
}

export function readChunkRequest(data: Buffer): ChunkPositionData | null {
  if (data.length !== BINARY_HEADER_SIZE + CHUNK_REQUEST_PAYLOAD_SIZE) return null;
  return {
    x: data.readInt32LE(BINARY_HEADER_SIZE),
    z: data.readInt32LE(BINARY_HEADER_SIZE + 4),
    generation: data.readUInt32LE(BINARY_HEADER_SIZE + 8),
  };
}

export function createChunkSnapshotPacket(
  sequence: number,
  chunk: ChunkPositionData,
  revision: number,
  encoded: EncodedChunkVoxels,
): Buffer {
  const packet = createBinaryPacket(
    BinaryOpcode.ChunkSnapshot,
    sequence,
    CHUNK_SNAPSHOT_HEADER_SIZE + encoded.data.length,
  );
  packet.writeUInt8(1, 3);
  let offset = BINARY_HEADER_SIZE;
  packet.writeInt32LE(chunk.x, offset);
  packet.writeInt32LE(chunk.z, offset + 4);
  packet.writeUInt32LE(revision, offset + 8);
  packet.writeUInt32LE(chunk.generation, offset + 12);
  packet.writeUInt32LE(encoded.runCount, offset + 16);
  offset += CHUNK_SNAPSHOT_HEADER_SIZE;
  encoded.data.copy(packet, offset);
  return packet;
}

export function encodeChunkVoxels(voxels: Uint16Array): EncodedChunkVoxels {
  if (voxels.length !== 16 * 128 * 16) throw new Error("ChunkSnapshot requires a full chunk");
  let runCount = 0;
  let previous = -1;
  let currentLength = 0;
  for (let index = 0; index < voxels.length; index++) {
    const voxel = voxels[index];
    if (voxel !== previous || currentLength === 0xffff) {
      runCount++;
      previous = voxel;
      currentLength = 1;
    } else currentLength++;
  }
  const data = Buffer.allocUnsafe(runCount * 4);
  let offset = 0;
  previous = voxels[0];
  currentLength = 0;
  for (let index = 0; index <= voxels.length; index++) {
    const voxel = index < voxels.length ? voxels[index] : -1;
    if (voxel === previous && currentLength < 0xffff) {
      currentLength++;
      continue;
    }
    data.writeUInt16LE(currentLength, offset);
    data.writeUInt16LE(previous, offset + 2);
    offset += 4;
    previous = voxel;
    currentLength = 1;
  }
  return { runCount, data };
}

export function readBlockChange(data: Buffer): BlockChangeData | null {
  if (data.length !== BINARY_HEADER_SIZE + BLOCK_CHANGED_PAYLOAD_SIZE) {
    return null;
  }

  return {
    position: {
      x: data.readInt32LE(BINARY_HEADER_SIZE),
      y: data.readInt32LE(BINARY_HEADER_SIZE + 4),
      z: data.readInt32LE(BINARY_HEADER_SIZE + 8),
    },
    voxel: data.readUInt16LE(BINARY_HEADER_SIZE + 12),
  };
}

export function readSelectedHotbarSlot(data: Buffer): number | null {
  if (data.length !== BINARY_HEADER_SIZE + 1) return null;
  return data.readUInt8(BINARY_HEADER_SIZE);
}

export function readDropSelectedItem(data: Buffer): boolean | null {
  if (data.length !== BINARY_HEADER_SIZE + 1) return null;
  const mode = data.readUInt8(BINARY_HEADER_SIZE);
  return mode <= 1 ? mode === 1 : null;
}

export function createContainerSlotChangedPacket(
  sequence: number,
  revision: number,
  slot: number,
  itemId: number,
  count: number,
  components?: CompoundTag,
  containerKind = 1,
  containerId = 0,
): Buffer {
  const encoded = encodeItemComponents(components);
  const packet = createBinaryPacket(BinaryOpcode.ContainerSlotChanged, sequence, CONTAINER_SLOT_CHANGED_BASE_PAYLOAD_SIZE + encoded.length);
  packet.writeUInt8(containerKind, BINARY_HEADER_SIZE);
  packet.writeUInt32LE(containerId, BINARY_HEADER_SIZE + 1);
  packet.writeUInt32LE(revision, BINARY_HEADER_SIZE + 5);
  packet.writeUInt16LE(slot, BINARY_HEADER_SIZE + 9);
  packet.writeUInt16LE(itemId, BINARY_HEADER_SIZE + 11);
  packet.writeUInt16LE(count, BINARY_HEADER_SIZE + 13);
  packet.writeUInt32LE(encoded.length, BINARY_HEADER_SIZE + 15);
  encoded.copy(packet, BINARY_HEADER_SIZE + 19);
  return packet;
}

export function createContainerSnapshotPacket(sequence: number, snapshot: InventorySnapshotData,
  containerKind = 1, containerId = 0): Buffer {
  const encodedSlots = snapshot.slots.map(slot => encodeItemComponents(slot.components));
  const payloadLength = 12 + encodedSlots.reduce((total, encoded) => total + 8 + encoded.length, 0);
  const packet = createBinaryPacket(BinaryOpcode.ContainerSnapshot, sequence, payloadLength);
  let offset = BINARY_HEADER_SIZE;
  packet.writeUInt8(containerKind, offset); packet.writeUInt32LE(containerId, offset + 1);
  packet.writeUInt32LE(snapshot.revision, offset + 5);
  packet.writeUInt8(snapshot.selectedHotbarSlot, offset + 9);
  packet.writeUInt16LE(snapshot.slots.length, offset + 10);
  offset += 12;
  snapshot.slots.forEach((slot, index) => {
    const encoded = encodedSlots[index];
    packet.writeUInt16LE(slot.itemId, offset);
    packet.writeUInt16LE(slot.count, offset + 2);
    packet.writeUInt32LE(encoded.length, offset + 4);
    encoded.copy(packet, offset + 8);
    offset += 8 + encoded.length;
  });
  return packet;
}

export function createPlayerInventorySnapshotPacket(sequence: number, snapshot: InventorySnapshotData): Buffer {
  return createContainerSnapshotPacket(sequence, snapshot, 1, 0);
}

export function readContainerMove(data: Buffer): ContainerMoveData | null {
  if (data.length !== BINARY_HEADER_SIZE + CONTAINER_MOVE_PAYLOAD_SIZE) return null;
  const readAddress = (offset: number): ContainerSlotAddressData => ({
    kind: data.readUInt8(offset),
    id: data.readUInt32LE(offset + 1),
    slot: data.readUInt16LE(offset + 5),
  });
  return {
    source: readAddress(BINARY_HEADER_SIZE),
    destination: readAddress(BINARY_HEADER_SIZE + 7),
    count: data.readUInt16LE(BINARY_HEADER_SIZE + 14),
    sourceRevision: data.readUInt32LE(BINARY_HEADER_SIZE + 16),
    destinationRevision: data.readUInt32LE(BINARY_HEADER_SIZE + 20),
    operation: data.readUInt8(BINARY_HEADER_SIZE + 24),
  };
}

export function parseJsonEnvelope(text: string): JsonEnvelope {
  const value: unknown = JSON.parse(text);
  if (typeof value !== "object" || value === null) {
    throw new Error("JSON packet must be an object");
  }

  const envelope = value as Partial<JsonEnvelope>;
  if (envelope.v !== PROTOCOL_VERSION || typeof envelope.type !== "string") {
    throw new Error("Unsupported JSON packet");
  }

  return envelope as JsonEnvelope;
}
