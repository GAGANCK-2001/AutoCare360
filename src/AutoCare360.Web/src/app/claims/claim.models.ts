export type ClaimStatus = 'Draft' | 'Submitted' | 'UnderReview' | 'Approved' | 'Rejected' | 'Closed';
export interface ClaimIntake { revisionId: string; summary: string; incidentDate: string; insurer: string }
export interface DisclosureConsent {
  recipient: string; scope: 'Estimate'; revisionId: string;
  method: 'InPerson' | 'Phone' | 'Written'; verifiedAtUtc: string; reference: string;
}
export interface ClaimSubmission {
  id: string; sequence: number; estimateId: string; revisionId: string; amount: number; currency: string;
  recipient: string; scope: string; method: string; verifiedAtUtc: string; submittedById: string; submittedAtUtc: string;
}
export interface ClaimDecision {
  submissionId: string; outcome: 'Approved' | 'Rejected'; amount: number; currency: string;
  reason: string | null; actorId: string; decidedAtUtc: string;
}
export interface ClaimEvent { sequence: number; action: string; actorId: string; atUtc: string; reason: string | null }
export interface Claim extends ClaimIntake {
  id: string; repairOrderId: string; estimateId: string; number: number; claimNumber: string; status: ClaimStatus;
  submittedById: string | null; reviewedById: string | null; version: string;
  submissions: ClaimSubmission[]; decisions: ClaimDecision[]; history: ClaimEvent[];
}
export interface ClaimPage { items: Claim[]; pageNumber: number; pageSize: number; totalCount: number; totalPages: number }
export interface EligibleOrder {
  repairOrderId: string; orderNumber: string; estimateId: string; revisionId: string; amount: number; currency: string;
}
