import { AccountStore } from "./accounts";
import { InvalidProviderProofError, verifyYandexSignedEnvelope } from "./commerce-providers";

export interface IdentityProviderAdapter {
  readonly provider: string;
  verifySubject(proof: unknown): Promise<string>;
}

export class YandexGamesIdentityProvider implements IdentityProviderAdapter {
  readonly provider = "yandex-games";
  constructor(private readonly secret: string, private readonly maximumSignatureAgeSeconds = 900) {}
  async verifySubject(proof: unknown): Promise<string> {
    const envelope = verifyYandexSignedEnvelope(this.secret, proof, this.maximumSignatureAgeSeconds);
    if (typeof envelope.data !== "object" || envelope.data === null || Array.isArray(envelope.data))
      throw new InvalidProviderProofError();
    const data = envelope.data as Record<string, unknown>;
    const subject = [data.uniqueID, data.uniqueId, data.uid, data.id].find(value => typeof value === "string");
    if (typeof subject !== "string" || subject.length < 1 || subject.length > 256) throw new InvalidProviderProofError();
    return subject;
  }
}

export class IdentityLinkService {
  private readonly providers = new Map<string, IdentityProviderAdapter>();
  constructor(private readonly accounts: AccountStore, providers: readonly IdentityProviderAdapter[]) {
    for (const provider of providers) this.providers.set(provider.provider, provider);
  }
  async link(accountId: string, provider: string, proof: unknown): Promise<{ provider: string; linked: boolean }> {
    const adapter = this.providers.get(provider);
    if (!adapter) throw new InvalidProviderProofError();
    return this.accounts.linkProviderIdentity(accountId, provider, await adapter.verifySubject(proof));
  }
}
