import { createHmac, timingSafeEqual } from "node:crypto";

export interface VerifiedProviderPurchase {
  provider: string;
  transactionId: string;
  providerProductId: string;
  developerPayload: string;
  purchasedAt: string;
  evidence: string;
}

export interface CommerceProviderAdapter {
  readonly provider: string;
  verify(proof: unknown): Promise<VerifiedProviderPurchase>;
  verifyMany?(proof: unknown): Promise<readonly VerifiedProviderPurchase[]>;
}

export class InvalidProviderProofError extends Error {
  constructor() { super("Provider purchase proof is invalid"); }
}

export interface YandexSignedEnvelope {
  algorithm?: unknown;
  issuedAt?: unknown;
  data?: unknown;
}

interface YandexPurchaseData {
  token?: unknown;
  product?: unknown;
  developerPayload?: unknown;
}

export function verifyYandexSignedEnvelope(secret: string, proof: unknown, maximumAgeSeconds: number): YandexSignedEnvelope {
  if (typeof proof !== "string" || proof.length < 3 || proof.length > 128 * 1024) throw new InvalidProviderProofError();
  const parts = proof.split(".");
  if (parts.length !== 2 || !parts[0] || !parts[1] ||
      !/^[A-Za-z0-9+/]+={0,2}$/.test(parts[0]) || !/^[A-Za-z0-9+/]+={0,2}$/.test(parts[1]))
    throw new InvalidProviderProofError();
  let supplied: Buffer; let message: Buffer;
  try { supplied = Buffer.from(parts[0], "base64"); message = Buffer.from(parts[1], "base64"); }
  catch { throw new InvalidProviderProofError(); }
  const expected = createHmac("sha256", secret).update(message).digest();
  if (supplied.length !== expected.length || !timingSafeEqual(supplied, expected)) throw new InvalidProviderProofError();
  let parsed: unknown;
  try { parsed = JSON.parse(message.toString("utf8")); } catch { throw new InvalidProviderProofError(); }
  if (typeof parsed !== "object" || parsed === null || Array.isArray(parsed)) throw new InvalidProviderProofError();
  const envelope = parsed as YandexSignedEnvelope;
  if (envelope.algorithm !== "HMAC-SHA256" || !Number.isSafeInteger(envelope.issuedAt)) throw new InvalidProviderProofError();
  const issuedAt = Number(envelope.issuedAt);
  const now = Math.floor(Date.now() / 1_000);
  if (issuedAt > now + 60 || issuedAt < now - maximumAgeSeconds) throw new InvalidProviderProofError();
  return envelope;
}

function yandexPurchase(proof: string, issuedAt: number, input: unknown): VerifiedProviderPurchase {
  if (typeof input !== "object" || input === null || Array.isArray(input)) throw new InvalidProviderProofError();
  const value = input as YandexPurchaseData;
  if (typeof value.token !== "string" || !/^[A-Za-z0-9_.:-]{1,128}$/.test(value.token) ||
      typeof value.developerPayload !== "string" || !/^vci1_[A-Za-z0-9_-]{24,}$/.test(value.developerPayload) ||
      typeof value.product !== "object" || value.product === null || Array.isArray(value.product))
    throw new InvalidProviderProofError();
  const productId = (value.product as Record<string, unknown>).id;
  if (typeof productId !== "string" || productId.length < 1 || productId.length > 128) throw new InvalidProviderProofError();
  return {
    provider: "yandex-games",
    transactionId: value.token,
    providerProductId: productId,
    developerPayload: value.developerPayload,
    purchasedAt: new Date(issuedAt * 1_000).toISOString(),
    evidence: proof,
  };
}

/** Verifies the documented `<HMAC base64>.<JSON base64>` Yandex Games signed-payments contract. */
export class YandexGamesCommerceProvider implements CommerceProviderAdapter {
  readonly provider = "yandex-games";
  constructor(private readonly secret: string, private readonly maximumSignatureAgeSeconds = 900) {
    // Yandex generates this key; its format/length is provider-owned, not ours.
    if (!secret) throw new Error("CONTROL_PLANE_YANDEX_GAMES_SECRET is required");
    if (!Number.isSafeInteger(maximumSignatureAgeSeconds) || maximumSignatureAgeSeconds < 60)
      throw new Error("Yandex signature maximum age must be at least 60 seconds");
  }

  async verify(proof: unknown): Promise<VerifiedProviderPurchase> {
    const envelope = verifyYandexSignedEnvelope(this.secret, proof, this.maximumSignatureAgeSeconds);
    if (Array.isArray(envelope.data)) throw new InvalidProviderProofError();
    return yandexPurchase(proof as string, Number(envelope.issuedAt), envelope.data);
  }

  async verifyMany(proof: unknown): Promise<readonly VerifiedProviderPurchase[]> {
    const envelope = verifyYandexSignedEnvelope(this.secret, proof, this.maximumSignatureAgeSeconds);
    const values = Array.isArray(envelope.data) ? envelope.data : [envelope.data];
    if (values.length > 100) throw new InvalidProviderProofError();
    return values.map(value => yandexPurchase(proof as string, Number(envelope.issuedAt), value));
  }
}

interface FakePurchasePayload {
  transactionId: string;
  productId: string;
  developerPayload: string;
  purchasedAt: string;
}

function encode(value: string | Buffer): string {
  return Buffer.from(value).toString("base64url");
}

export function createFakeCommerceProof(secret: string, payload: FakePurchasePayload): string {
  if (secret.length < 32) throw new Error("Fake commerce secret must contain at least 32 characters");
  const encoded = encode(JSON.stringify(payload));
  const signature = createHmac("sha256", secret).update(encoded).digest("base64url");
  return `${encoded}.${signature}`;
}

export class FakeCommerceProvider implements CommerceProviderAdapter {
  readonly provider = "fake";
  constructor(private readonly secret: string) {
    if (secret.length < 32) throw new Error("CONTROL_PLANE_FAKE_COMMERCE_SECRET must contain at least 32 characters");
  }

  async verify(proof: unknown): Promise<VerifiedProviderPurchase> {
    if (typeof proof !== "string" || proof.length > 8_192) throw new InvalidProviderProofError();
    const [encoded, supplied, extra] = proof.split(".");
    if (!encoded || !supplied || extra !== undefined) throw new InvalidProviderProofError();
    const expected = createHmac("sha256", this.secret).update(encoded).digest();
    let actual: Buffer;
    try { actual = Buffer.from(supplied, "base64url"); } catch { throw new InvalidProviderProofError(); }
    if (actual.length !== expected.length || !timingSafeEqual(actual, expected)) throw new InvalidProviderProofError();
    let value: unknown;
    try { value = JSON.parse(Buffer.from(encoded, "base64url").toString("utf8")); }
    catch { throw new InvalidProviderProofError(); }
    if (typeof value !== "object" || value === null || Array.isArray(value)) throw new InvalidProviderProofError();
    const payload = value as Record<string, unknown>;
    const purchasedAt = typeof payload.purchasedAt === "string" ? payload.purchasedAt : "";
    if (typeof payload.transactionId !== "string" || !/^[A-Za-z0-9_.:-]{1,128}$/.test(payload.transactionId) ||
        typeof payload.productId !== "string" || payload.productId.length < 1 || payload.productId.length > 128 ||
        typeof payload.developerPayload !== "string" || !/^vci1_[A-Za-z0-9_-]{24,}$/.test(payload.developerPayload) ||
        Number.isNaN(new Date(purchasedAt).getTime())) throw new InvalidProviderProofError();
    return {
      provider: this.provider,
      transactionId: payload.transactionId,
      providerProductId: payload.productId,
      developerPayload: payload.developerPayload,
      purchasedAt,
      evidence: proof,
    };
  }
}
