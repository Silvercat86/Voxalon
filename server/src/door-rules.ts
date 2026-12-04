import { BlockPositionData } from "./protocol";

export const OAK_DOOR_BLOCK_ID = 49;

export function doorState(voxel: number): number | undefined {
  const state = (voxel >>> 8) & 0xff;
  return (voxel & 0xff) === OAK_DOOR_BLOCK_ID && state < 16 ? state : undefined;
}

export function pairedDoorPosition(position: BlockPositionData, state: number): BlockPositionData {
  return { x: position.x, y: position.y + ((state & 4) !== 0 ? -1 : 1), z: position.z };
}

export function pairedDoorState(state: number): number { return state ^ 4; }
export function toggledDoorState(state: number): number { return state ^ 8; }

export function validDoorPair(voxel: number, otherVoxel: number): boolean {
  const state = doorState(voxel);
  return state !== undefined && doorState(otherVoxel) === pairedDoorState(state);
}
