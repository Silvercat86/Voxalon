export interface WorldEventModule {
  id: string;
  recover(): Promise<void>;
  tick(now: number): Promise<void>;
}

/** Drives independent world events without giving any one event its own server timer. */
export class WorldEventSystem {
  private readonly modules = new Map<string, WorldEventModule>();
  private ticking = false;

  public constructor(private readonly onError: (id: string, error: unknown) => void) {}

  public register(module: WorldEventModule): void {
    if (!module.id || this.modules.has(module.id)) throw new Error("Duplicate world event module");
    this.modules.set(module.id, module);
  }

  public async recover(): Promise<void> {
    for (const module of this.modules.values()) await module.recover();
  }

  public async tick(now = Date.now()): Promise<void> {
    if (this.ticking) return;
    this.ticking = true;
    try {
      await Promise.all([...this.modules.values()].map(async module => {
        try { await module.tick(now); }
        catch (error) { this.onError(module.id, error); }
      }));
    } finally { this.ticking = false; }
  }
}
