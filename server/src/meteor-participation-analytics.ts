/** One semantic event per connection and Meteor stage; movement ticks only check the threshold. */
export class MeteorParticipationAnalytics {
  private eventId?: string;
  private exposed = false;
  private arrived = false;
  private opened = false;

  expose(eventId: string, serverCcu: number): Record<string, string | number> | undefined {
    if (this.eventId !== eventId) {
      this.eventId = eventId;
      this.exposed = false;
      this.arrived = false;
      this.opened = false;
    }
    if (this.exposed) return undefined;
    this.exposed = true;
    return { meteor_event_id: eventId, server_ccu: serverCcu };
  }

  arrive(eventId: string, distance: number, elapsedMs: number): Record<string, string | number> | undefined {
    if (this.eventId !== eventId || !this.exposed || this.arrived || distance > 64) return undefined;
    this.arrived = true;
    return { meteor_event_id: eventId, distance: Math.round(distance), time_since_session_ready_ms: elapsedMs };
  }

  open(eventId: string): Record<string, string> | undefined {
    if (this.eventId !== eventId || !this.exposed || this.opened) return undefined;
    this.opened = true;
    return { meteor_event_id: eventId };
  }
}
