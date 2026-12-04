export interface MovementPoint {
  x: number;
  y: number;
  z: number;
}

export interface MovementLimits {
  maxHorizontalSpeed: number;
  maxVerticalSpeed: number;
  maxDownwardSpeed: number;
  networkTolerance: number;
  verticalTolerance: number;
  minimumY: number;
  maximumY: number;
  maximumHorizontalCoordinate: number;
}

export const defaultMovementLimits: MovementLimits = {
  maxHorizontalSpeed: 12,
  maxVerticalSpeed: 20,
  // A player spawned high above terrain reaches roughly 28 blocks/s before
  // landing. Keep upward movement strict while allowing legitimate free fall.
  maxDownwardSpeed: 40,
  networkTolerance: 0.75,
  verticalTolerance: 1.25,
  minimumY: 0,
  maximumY: 127,
  maximumHorizontalCoordinate: 1_600,
};

export function isTransformSane(next: MovementPoint, limits = defaultMovementLimits): boolean {
  return Number.isFinite(next.x) && Number.isFinite(next.y) && Number.isFinite(next.z) &&
    Math.abs(next.x) <= limits.maximumHorizontalCoordinate &&
    Math.abs(next.z) <= limits.maximumHorizontalCoordinate &&
    next.y >= limits.minimumY && next.y <= limits.maximumY;
}

/** Server-time movement allowance shared by packets delivered in a network burst.
 * Only elapsed server time refills it; packet count and client timestamps do not.
 */
export class MovementTimeBudget {
  private horizontalSeconds: number;
  private verticalSeconds: number;
  private updatedAt: number;

  public constructor(now: number, private readonly limits: MovementLimits = defaultMovementLimits) {
    this.updatedAt = now;
    this.horizontalSeconds = limits.networkTolerance / limits.maxHorizontalSpeed;
    this.verticalSeconds = limits.verticalTolerance / limits.maxVerticalSpeed;
  }

  public reset(now: number): void {
    this.updatedAt = now;
    this.horizontalSeconds = this.limits.networkTolerance / this.limits.maxHorizontalSpeed;
    this.verticalSeconds = this.limits.verticalTolerance / this.limits.maxVerticalSpeed;
  }

  public tryAccept(previous: MovementPoint | undefined, next: MovementPoint, now: number): boolean {
    if (!isTransformSane(next, this.limits)) return false;
    if (previous === undefined) { this.reset(now); return true; }

    const elapsedSeconds = Math.max(0, now - this.updatedAt) / 1000;
    this.updatedAt = now;
    this.horizontalSeconds = Math.min(1 + this.limits.networkTolerance / this.limits.maxHorizontalSpeed,
      this.horizontalSeconds + elapsedSeconds);
    this.verticalSeconds = Math.min(1 + this.limits.verticalTolerance / this.limits.maxVerticalSpeed,
      this.verticalSeconds + elapsedSeconds);

    const horizontalCost = Math.hypot(next.x - previous.x, next.z - previous.z) / this.limits.maxHorizontalSpeed;
    const verticalDelta = next.y - previous.y;
    const verticalSpeed = verticalDelta < 0 ? this.limits.maxDownwardSpeed : this.limits.maxVerticalSpeed;
    const verticalCost = Math.abs(verticalDelta) / verticalSpeed;
    if (horizontalCost > this.horizontalSeconds + 1e-9 || verticalCost > this.verticalSeconds + 1e-9)
      return false;
    this.horizontalSeconds -= horizontalCost;
    this.verticalSeconds -= verticalCost;
    return true;
  }
}
