export interface OwnershipHandoffSession {
  handoffFrozen?: boolean;
}

export type OwnershipHandoffResult =
  | { ok: true }
  | { ok: false; error: unknown };

/** Freezes the current owner across the strict persistence boundary. */
export async function persistOwnershipHandoff(
  session: OwnershipHandoffSession,
  persist: () => Promise<void>,
): Promise<OwnershipHandoffResult> {
  session.handoffFrozen = true;
  try {
    await persist();
    return { ok: true };
  } catch (error) {
    session.handoffFrozen = false;
    return { ok: false, error };
  }
}
