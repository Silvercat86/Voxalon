import { DonationListing } from "./donation-catalog";

export interface CentralCommerceCatalogOptions {
  baseUrl?: string;
  serviceToken?: string;
  provider: string;
  refreshIntervalMs: number;
  requestTimeoutMs: number;
  onError?: (event: string, fields: Record<string, unknown>) => void;
}

interface CatalogProduct { productId?: unknown; displayName?: unknown; description?: unknown;
  displayNameRu?: unknown; displayNameEn?: unknown; descriptionRu?: unknown; descriptionEn?: unknown;
  productType?: unknown; providerProductId?: unknown; }
interface CatalogResponse { products?: CatalogProduct[]; }

/** Read-only cache. A control-plane failure disables the storefront; it never enables a stale SKU. */
export class CentralCommerceCatalog {
  private listings: readonly DonationListing[] = [];
  private readonly enabled: boolean;
  private timer?: NodeJS.Timeout;

  constructor(private readonly options: CentralCommerceCatalogOptions) {
    this.enabled = Boolean(options.baseUrl && options.serviceToken);
  }

  current(): readonly DonationListing[] { return this.listings; }

  start(): void {
    if (!this.enabled) return;
    void this.refresh();
    this.timer = setInterval(() => void this.refresh(), this.options.refreshIntervalMs);
    this.timer.unref();
  }

  stop(): void { if (this.timer) clearInterval(this.timer); }

  async refresh(): Promise<void> {
    if (!this.enabled) { this.listings = []; return; }
    try {
      const response = await fetch(new URL("/internal/v1/commerce/catalog", this.options.baseUrl), {
        method: "POST",
        headers: { authorization: `Bearer ${this.options.serviceToken}`, "content-type": "application/json" },
        body: JSON.stringify({ provider: this.options.provider }),
        signal: AbortSignal.timeout(this.options.requestTimeoutMs),
      });
      if (!response.ok) throw new Error(`status_${response.status}`);
      const body = await response.json() as CatalogResponse;
      if (!Array.isArray(body.products)) throw new Error("invalid_catalog_response");
      this.listings = body.products.map(toListing).filter((value): value is DonationListing => value !== undefined);
    } catch (error) {
      this.listings = [];
      this.options.onError?.("central_commerce_catalog_refresh_failed", {
        message: error instanceof Error ? error.message : "unknown",
      });
    }
  }
}

function toListing(value: CatalogProduct): DonationListing | undefined {
  if (typeof value.productId !== "string" || !validIdentifier(value.productId, 64) ||
      typeof value.providerProductId !== "string" || !validIdentifier(value.providerProductId, 128) ||
      typeof value.displayName !== "string" || !validText(value.displayName, 80) ||
      typeof value.description !== "string" || !validText(value.description, 160) ||
      (value.productType !== "currency" && value.productType !== "entitlement")) return undefined;
  return {
    id: value.productId,
    title: typeof value.displayNameRu === "string" && validText(value.displayNameRu, 80) ? value.displayNameRu : value.displayName,
    description: typeof value.descriptionRu === "string" && validText(value.descriptionRu, 160) ? value.descriptionRu : value.description,
    titleEn: typeof value.displayNameEn === "string" && validText(value.displayNameEn, 80) ? value.displayNameEn : value.displayName,
    descriptionEn: typeof value.descriptionEn === "string" && validText(value.descriptionEn, 160) ? value.descriptionEn : value.description,
    itemId: value.productType === "currency" ? 1804 : 1805,
    priceLabel: "Итоговая цена — в окне Яндекс Игр", providerProductId: value.providerProductId,
  };
}

function validIdentifier(value: string, maximum: number): boolean {
  return value.length > 0 && value.length <= maximum && /^[a-z0-9][a-z0-9_.:-]*$/i.test(value);
}

/** Product text is player-visible and may be localized; only control characters are forbidden. */
function validText(value: string, maximum: number): boolean {
  return value.trim().length > 0 && value.length <= maximum && !/[\u0000-\u001f\u007f]/.test(value);
}
