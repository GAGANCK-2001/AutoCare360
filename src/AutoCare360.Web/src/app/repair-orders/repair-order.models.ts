import type { Intake } from '../service-requests/service-request.models';

export interface RepairOrder {
  id: string; orderNumber: string; sourceRequestId: string; sourceRequestNumber: string;
  customerId: string; vehicleId: string; status: 'Open'; intake: Intake;
  createdById: string; createdAtUtc: string; version: string;
}
export interface RepairOrderPage {
  items: RepairOrder[]; pageNumber: number; pageSize: number; totalCount: number;
  totalPages: number; hasPreviousPage: boolean; hasNextPage: boolean;
}
