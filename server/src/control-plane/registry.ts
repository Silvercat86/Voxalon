import { Pool } from "pg";

export interface RegisteredServer {
  id: string;
  clusterId: string;
  name: string;
  nameI18n: { ru: string; en: string };
  description: string;
  descriptionI18n: { ru: string; en: string };
  modeId: string;
  worldId: string;
  webSocketUrl: string;
  protocolVersion: number;
  clientVersion: string;
  sessionApiUrl: string;
  onlinePlayers?: number;
}

export class ServerUnavailableError extends Error {
  constructor() { super("Requested server is unavailable"); }
}

export class RegistryStore {
  constructor(private readonly pool: Pool) {}

  async listCompatibleServers(clientVersion: string): Promise<RegisteredServer[]> {
    const result = await this.pool.query<{
      server_id: string; display_name: string; description: string; mode_id: string; world_id: string;
      display_name_ru: string | null; display_name_en: string | null;
      description_ru: string | null; description_en: string | null;
      websocket_url: string; protocol_version: number; client_version: string; cluster_id: string; session_api_url: string;
      online_players: number;
    }>(
      `SELECT s.server_id, s.display_name, s.description, s.display_name_ru, s.display_name_en,
              s.description_ru, s.description_en, s.mode_id, s.world_id, s.websocket_url, s.protocol_version, s.client_version,
              s.cluster_id, s.session_api_url, COALESCE(live.online_players, 0)::int AS online_players
       FROM registry.servers AS s
       JOIN registry.modes AS m ON m.mode_id=s.mode_id
       JOIN registry.worlds AS w ON w.world_id=s.world_id
       LEFT JOIN LATERAL (
         SELECT COUNT(*) AS online_players
           FROM sessions.connection_segments AS c
          WHERE c.server_id=s.server_id AND c.disconnected_at IS NULL
            AND c.last_heartbeat_at >= current_timestamp - interval '90 seconds'
       ) AS live ON TRUE
       WHERE s.status='active' AND m.status='active' AND w.status='active' AND s.client_version=$1
       ORDER BY s.display_name, s.server_id`,
      [clientVersion],
    );
    return result.rows.map(row => ({
      id: row.server_id, clusterId: row.cluster_id, name: row.display_name, description: row.description, modeId: row.mode_id,
      nameI18n: { ru: row.display_name_ru ?? row.display_name, en: row.display_name_en ?? row.display_name },
      descriptionI18n: { ru: row.description_ru ?? row.description, en: row.description_en ?? row.description },
      worldId: row.world_id, webSocketUrl: row.websocket_url, protocolVersion: row.protocol_version,
      clientVersion: row.client_version, sessionApiUrl: row.session_api_url, onlinePlayers: row.online_players,
    }));
  }

  async resolveCompatibleServer(serverId: string, clientVersion: string): Promise<RegisteredServer> {
    const result = await this.pool.query<{
      server_id: string; display_name: string; description: string; mode_id: string; world_id: string;
      display_name_ru: string | null; display_name_en: string | null;
      description_ru: string | null; description_en: string | null;
      websocket_url: string; protocol_version: number; client_version: string; cluster_id: string; session_api_url: string;
    }>(
      `SELECT s.server_id, s.display_name, s.description, s.display_name_ru, s.display_name_en,
              s.description_ru, s.description_en, s.mode_id, s.world_id, s.websocket_url, s.protocol_version, s.client_version,
              s.cluster_id, s.session_api_url
       FROM registry.servers AS s
       JOIN registry.modes AS m ON m.mode_id=s.mode_id
       JOIN registry.worlds AS w ON w.world_id=s.world_id
       WHERE s.server_id=$1 AND s.status='active' AND m.status='active' AND w.status='active' AND s.client_version=$2`,
      [serverId, clientVersion],
    );
    if (result.rows.length !== 1) throw new ServerUnavailableError();
    const row = result.rows[0];
    return {
      id: row.server_id, clusterId: row.cluster_id, name: row.display_name, description: row.description, modeId: row.mode_id,
      nameI18n: { ru: row.display_name_ru ?? row.display_name, en: row.display_name_en ?? row.display_name },
      descriptionI18n: { ru: row.description_ru ?? row.description, en: row.description_en ?? row.description },
      worldId: row.world_id, webSocketUrl: row.websocket_url, protocolVersion: row.protocol_version,
      clientVersion: row.client_version, sessionApiUrl: row.session_api_url,
    };
  }
}
