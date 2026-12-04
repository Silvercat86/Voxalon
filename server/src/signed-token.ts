import { randomUUID, sign, verify } from "node:crypto";

export interface SignedClaims {
  iss: string;
  aud: string;
  sub: string;
  typ: "identity" | "session";
  iat: number;
  exp: number;
  jti: string;
  ver: 1;
  serverId?: string;
  clusterId?: string;
  nickname?: string;
  launchId?: string;
  attemptId?: string;
  installation?: string;
}

interface TokenHeader { alg: "EdDSA"; typ: "VXT"; kid: string }

const encode = (value: unknown): string => Buffer.from(JSON.stringify(value)).toString("base64url");

export function issueSignedToken(
  claims: Omit<SignedClaims, "jti" | "ver"> & Partial<Pick<SignedClaims, "jti">>,
  privateKey: string | Buffer,
  keyId: string,
): string {
  const header: TokenHeader = { alg: "EdDSA", typ: "VXT", kid: keyId };
  const payload: SignedClaims = { ...claims, jti: claims.jti ?? randomUUID(), ver: 1 };
  const signingInput = `${encode(header)}.${encode(payload)}`;
  const signature = sign(null, Buffer.from(signingInput), privateKey).toString("base64url");
  return `${signingInput}.${signature}`;
}

export function verifySignedToken(
  token: string,
  publicKey: string | Buffer,
  expected: { issuer: string; audience: string; type: SignedClaims["typ"]; serverId?: string; clusterId?: string; now?: number },
): SignedClaims {
  const parts = token.split(".");
  if (parts.length !== 3 || parts.some(part => part.length === 0)) throw new Error("Malformed signed token");
  let header: Partial<TokenHeader>;
  let claims: Partial<SignedClaims>;
  try {
    header = JSON.parse(Buffer.from(parts[0], "base64url").toString("utf8")) as Partial<TokenHeader>;
    claims = JSON.parse(Buffer.from(parts[1], "base64url").toString("utf8")) as Partial<SignedClaims>;
  } catch {
    throw new Error("Malformed signed token payload");
  }
  if (header.alg !== "EdDSA" || header.typ !== "VXT" || typeof header.kid !== "string")
    throw new Error("Unsupported signed token header");
  const valid = verify(null, Buffer.from(`${parts[0]}.${parts[1]}`), publicKey, Buffer.from(parts[2], "base64url"));
  if (!valid) throw new Error("Invalid signed token signature");
  const now = expected.now ?? Math.floor(Date.now() / 1000);
  if (claims.ver !== 1 || claims.iss !== expected.issuer || claims.aud !== expected.audience ||
      claims.typ !== expected.type || typeof claims.sub !== "string" || claims.sub.length < 8 ||
      typeof claims.jti !== "string" || typeof claims.iat !== "number" || typeof claims.exp !== "number" ||
      claims.iat > now + 60 || claims.exp <= now)
    throw new Error("Invalid or expired signed token claims");
  if (expected.serverId !== undefined && claims.serverId !== expected.serverId)
    throw new Error("Session ticket targets another server");
  if (expected.clusterId !== undefined && claims.clusterId !== expected.clusterId)
    throw new Error("Session ticket targets another cluster");
  if (claims.nickname !== undefined && (typeof claims.nickname !== "string" || claims.nickname.length > 16))
    throw new Error("Invalid nickname in signed token");
  const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;
  if (claims.launchId !== undefined && (typeof claims.launchId !== "string" || !uuid.test(claims.launchId)) ||
      claims.attemptId !== undefined && (typeof claims.attemptId !== "string" || !uuid.test(claims.attemptId)) ||
      claims.installation !== undefined && (typeof claims.installation !== "string" || !/^[0-9a-f]{64}$/.test(claims.installation)))
    throw new Error("Invalid analytics identity in signed token");
  return claims as SignedClaims;
}
