/** Server-rendered commerce item after control-plane scope filtering. */
export interface DonationListing {
  id: string;
  title: string;
  titleEn?: string;
  description: string;
  descriptionEn?: string;
  itemId: number;
  priceLabel: string;
  providerProductId: string;
}
