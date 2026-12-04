export interface ServerTelemetryInterval {
  acceptedTransforms: number;
  rejectedTransforms: number;
  actionRejections: number;
  actionRejectionsByCode: Record<string, number>;
  reconnects: number;
  playerSaveCount: number;
  playerSaveFailures: number;
  playerSaveTotalMs: number;
  playerSaveMaxMs: number;
  networkTickCount: number;
  networkTickTotalMs: number;
  networkTickMaxMs: number;
  furnaceTickCount: number;
  furnaceTickTotalMs: number;
  furnaceTickMaxMs: number;
  dropSpawnCount: number;
  dropSpawnTotalMs: number;
  dropSpawnMaxMs: number;
  dropMotionTickCount: number;
  dropMotionTickTotalMs: number;
  dropMotionTickMaxMs: number;
  dropPhysicsTotalMs: number;
  dropPhysicsMaxMs: number;
  dropMotionFanoutTotalMs: number;
  dropMotionFanoutMaxMs: number;
  dropPickupScanCount: number;
  dropPickupScanTotalMs: number;
  dropPickupScanMaxMs: number;
  dropVisibilityScanCount: number;
  dropVisibilityScanTotalMs: number;
  dropVisibilityScanMaxMs: number;
  furnaceSmeltCompleted: number;
  furnaceDurableRecoveryTotal: number;
  furnaceDurableRecoveryFailedTotal: number;
  furnaceDestroyRecoveryTotal: number;
  furnaceDestroyRecoveryFailedTotal: number;
  furnacePersistenceFailureTotal: number;
  furnaceQuarantinedTotal: number;
}

export class ServerTelemetry {
  private interval: ServerTelemetryInterval = this.emptyInterval();

  public recordTransformAccepted(): void { this.interval.acceptedTransforms++; }
  public recordTransformRejected(): void { this.interval.rejectedTransforms++; }
  public recordReconnect(): void { this.interval.reconnects++; }

  public recordActionRejected(code: unknown): void {
    this.interval.actionRejections++;
    const key = typeof code === "string" && code.length > 0 ? code : "unknown";
    this.interval.actionRejectionsByCode[key] = (this.interval.actionRejectionsByCode[key] ?? 0) + 1;
  }

  public recordPlayerSave(durationMs: number, succeeded: boolean): void {
    this.interval.playerSaveCount++;
    this.interval.playerSaveTotalMs += Math.max(0, durationMs);
    this.interval.playerSaveMaxMs = Math.max(this.interval.playerSaveMaxMs, durationMs);
    if (!succeeded) this.interval.playerSaveFailures++;
  }

  public recordNetworkTick(durationMs: number): void {
    this.interval.networkTickCount++;
    this.interval.networkTickTotalMs += Math.max(0, durationMs);
    this.interval.networkTickMaxMs = Math.max(this.interval.networkTickMaxMs, durationMs);
  }
  public recordFurnaceTick(durationMs: number, smelts = 0): void {
    this.interval.furnaceTickCount++;
    this.interval.furnaceTickTotalMs += Math.max(0, durationMs);
    this.interval.furnaceTickMaxMs = Math.max(this.interval.furnaceTickMaxMs, durationMs);
    this.interval.furnaceSmeltCompleted += Math.max(0, Math.floor(smelts));
  }
  public recordDropSpawn(durationMs: number): void {
    this.interval.dropSpawnCount++;
    this.interval.dropSpawnTotalMs += durationMs;
    this.interval.dropSpawnMaxMs = Math.max(this.interval.dropSpawnMaxMs, durationMs);
  }
  public recordDropMotionTick(durationMs: number): void {
    this.interval.dropMotionTickCount++;
    this.interval.dropMotionTickTotalMs += durationMs;
    this.interval.dropMotionTickMaxMs = Math.max(this.interval.dropMotionTickMaxMs, durationMs);
  }
  public recordDropPhysics(durationMs: number): void {
    this.interval.dropPhysicsTotalMs += durationMs;
    this.interval.dropPhysicsMaxMs = Math.max(this.interval.dropPhysicsMaxMs, durationMs);
  }
  public recordDropMotionFanout(durationMs: number): void {
    this.interval.dropMotionFanoutTotalMs += durationMs;
    this.interval.dropMotionFanoutMaxMs = Math.max(this.interval.dropMotionFanoutMaxMs, durationMs);
  }
  public recordDropPickupScan(durationMs: number): void {
    this.interval.dropPickupScanCount++;
    this.interval.dropPickupScanTotalMs += durationMs;
    this.interval.dropPickupScanMaxMs = Math.max(this.interval.dropPickupScanMaxMs, durationMs);
  }
  public recordDropVisibilityScan(durationMs: number): void {
    this.interval.dropVisibilityScanCount++;
    this.interval.dropVisibilityScanTotalMs += durationMs;
    this.interval.dropVisibilityScanMaxMs = Math.max(this.interval.dropVisibilityScanMaxMs, durationMs);
  }
  public recordFurnaceRecovery(succeeded: boolean, destroy = false): void {
    if (destroy) {
      if (succeeded) this.interval.furnaceDestroyRecoveryTotal++;
      else this.interval.furnaceDestroyRecoveryFailedTotal++;
    } else if (succeeded) this.interval.furnaceDurableRecoveryTotal++;
    else this.interval.furnaceDurableRecoveryFailedTotal++;
  }
  public recordFurnacePersistenceFailure(): void { this.interval.furnacePersistenceFailureTotal++; }
  public recordFurnaceQuarantined(): void { this.interval.furnaceQuarantinedTotal++; }

  public snapshotAndReset(): ServerTelemetryInterval {
    const snapshot = this.interval;
    this.interval = this.emptyInterval();
    return snapshot;
  }

  private emptyInterval(): ServerTelemetryInterval {
    return {
      acceptedTransforms: 0,
      rejectedTransforms: 0,
      actionRejections: 0,
      actionRejectionsByCode: {},
      reconnects: 0,
      playerSaveCount: 0,
      playerSaveFailures: 0,
      playerSaveTotalMs: 0,
      playerSaveMaxMs: 0,
      networkTickCount: 0,
      networkTickTotalMs: 0,
      networkTickMaxMs: 0,
      furnaceTickCount: 0,
      furnaceTickTotalMs: 0,
      furnaceTickMaxMs: 0,
      dropSpawnCount: 0,
      dropSpawnTotalMs: 0,
      dropSpawnMaxMs: 0,
      dropMotionTickCount: 0,
      dropMotionTickTotalMs: 0,
      dropMotionTickMaxMs: 0,
      dropPhysicsTotalMs: 0,
      dropPhysicsMaxMs: 0,
      dropMotionFanoutTotalMs: 0,
      dropMotionFanoutMaxMs: 0,
      dropPickupScanCount: 0,
      dropPickupScanTotalMs: 0,
      dropPickupScanMaxMs: 0,
      dropVisibilityScanCount: 0,
      dropVisibilityScanTotalMs: 0,
      dropVisibilityScanMaxMs: 0,
      furnaceSmeltCompleted: 0,
      furnaceDurableRecoveryTotal: 0,
      furnaceDurableRecoveryFailedTotal: 0,
      furnaceDestroyRecoveryTotal: 0,
      furnaceDestroyRecoveryFailedTotal: 0,
      furnacePersistenceFailureTotal: 0,
      furnaceQuarantinedTotal: 0,
    };
  }
}
