export interface PriceLine {
  type: 'Labor' | 'Part' | 'Fee'; description: string; quantity: number; unitRate: number;
  discountRate: number; taxRate: number; gross: number; discount: number; net: number; tax: number; total: number;
}
export interface BillSource { lineIndex: number; taskId: string; laborRecordId: string | null; issueIds: string[]; returnIds: string[]; quantity: number; price: PriceLine }
export interface InvoiceSnapshot {
  orderId: string; executionId: string; authorizationId: string; estimateId: string; revisionId: string;
  inspectionSequence: number; policy: { currency: string; minorUnits: number; version: string };
  lines: BillSource[]; net: number; tax: number; total: number;
}
export interface Invoice {
  id: string; number: string | null; state: 0 | 1; currency: string; total: number; allocated: number;
  outstanding: number; version: string; snapshot: InvoiceSnapshot;
  history: { action: string; actorId: string; atUtc: string }[];
}
export interface InvoicePage { items: Invoice[]; pageNumber: number; pageSize: number; totalCount: number }
export interface EligibleOrder { orderId: string; executionId: string; estimateId: string; revisionId: string; executionVersion: string }
export interface EligiblePage { items: EligibleOrder[]; pageNumber: number; pageSize: number; totalCount: number }
export interface Payment { id: string; amount: number; currency: string; method: string; receivedAtUtc: string; reversed: boolean }