export type EstimateStatus = 'Draft' | 'Submitted' | 'Approved' | 'Declined' | 'Expired' | 'Cancelled';
export type LineType = 'Labor' | 'Part' | 'Fee';
export interface EstimateLineInput { type: LineType; description: string; quantity: number; unitRate: number; discountRate: number }
export interface PricedLine extends EstimateLineInput { taxRate: number; gross: number; discount: number; net: number; tax: number; total: number }
export interface PriceSnapshot {
  policy: { currency: string; minorUnits: number; taxRate: number; maxDiscountRate: number; version: string; calculationRule: string };
  lines: PricedLine[]; net: number; tax: number; total: number;
}
export interface EstimateRevision { id: string; sequence: number; pricing: PriceSnapshot; submittedAtUtc: string | null; expiresAtUtc: string | null }
export interface EstimateHistory { action: string; revisionId: string; actorId: string; atUtc: string; reason: string | null; evidenceMethod: string | null; verifiedAtUtc: string | null }
export interface Estimate {
  id: string; repairOrderId: string; estimateNumber: string; status: EstimateStatus; version: string;
  currentRevision: EstimateRevision; revisions: EstimateRevision[]; history: EstimateHistory[];
}
export interface EstimatePage { items: Estimate[]; pageNumber: number; pageSize: number; totalCount: number; totalPages: number }
export interface EstimateDraft { lines: EstimateLineInput[] }
export interface ConsentEvidence { reference: string; method: 'InPerson' | 'Phone' | 'Written'; verifiedAtUtc: string }
