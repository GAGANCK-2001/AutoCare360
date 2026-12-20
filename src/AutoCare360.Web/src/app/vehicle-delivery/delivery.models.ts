export type DeliveryState = 'Ready' | 'Completed' | 'Cancelled';
export type RecipientCategory = 'Customer' | 'Representative';
export type VerificationMethod = 'InPerson' | 'Phone' | 'Written';
export type OdometerUnit = 'Km' | 'Mi';
export interface DeliverySource {
  orderId: string; executionId: string; invoiceId: string; estimateId: string; revisionId: string; version: string;
}
export interface Handover {
  category: RecipientCategory; method: VerificationMethod; reference: string; verifiedAtUtc: string;
  odometer: number; unit: OdometerUnit; condition: string; items: string[];
}
export interface Delivery {
  id: string; orderId: string; executionId: string; invoiceId: string; estimateId: string; revisionId: string;
  state: DeliveryState; version: string; sourceVersion: string; plannedPickupUtc: string | null;
  handover: Handover | null; completedBy: string | null; completedAtUtc: string | null;
  history: { action: string; actorId: string; atUtc: string; reason: string | null }[];
}
export interface DeliveryPage<T> { items: T[]; pageNumber: number; pageSize: number; totalCount: number }