export const statuses = ['New', 'Scheduled', 'CheckedIn', 'Cancelled', 'Converted'] as const;
export const types = ['Maintenance', 'MechanicalRepair', 'AccidentRepair', 'Diagnostic'] as const;
export const sources = ['WalkIn', 'Telephone', 'Appointment'] as const;
export const priorities = ['Normal', 'High', 'Urgent'] as const;
export const units = ['Km', 'Mi'] as const;
export type RequestStatus = typeof statuses[number];
export type RequestType = typeof types[number];
export type RequestSource = typeof sources[number];
export type Priority = typeof priorities[number];
export type Unit = typeof units[number];

export interface Intake {
  type: RequestType; source: RequestSource; priority: Priority;
  reportedConcerns: string; items: string[]; notes: string | null;
  odometer: number | null; odometerUnit: Unit | null;
}
export interface ServiceRequest {
  id: string; requestNumber: string; customerId: string; vehicleId: string;
  details: Intake; status: RequestStatus; appointmentUtc: string | null;
  appointmentTimeZone: string | null; checkedInAtUtc: string | null;
  cancellationReason: string | null; createdById: string; updatedById: string;
  createdAtUtc: string; updatedAtUtc: string | null; version: string;
  history: { previous: RequestStatus | null; current: RequestStatus; actorId: string; atUtc: string; action: string }[];
}
export interface ServiceRequestPage {
  items: ServiceRequest[]; pageNumber: number; pageSize: number; totalCount: number;
  totalPages: number; hasPreviousPage: boolean; hasNextPage: boolean;
}
export interface ServiceRequestQuery {
  pageNumber: number; pageSize: number; search?: string; status?: RequestStatus | '';
  type?: RequestType | ''; source?: RequestSource | ''; priority?: Priority | '';
  customerId?: string; vehicleId?: string; appointmentFromUtc?: string; appointmentToUtc?: string;
  sortBy: 'createdAtUtc' | 'requestNumber' | 'appointmentUtc' | 'priority' | 'status';
  sortDirection: 'asc' | 'desc';
}
export interface CreateRequest extends Intake { customerId: string; vehicleId: string }
export interface UpdateRequest extends Intake { version: string }
export function appointmentLabel(utc: string | null, zone: string | null): string {
  if (!utc) return 'Not scheduled';
  if (!zone) return 'Time zone unavailable';
  // SQL datetime2 values may be serialized without a UTC suffix.
  const instant = new Date(/[zZ]|[+-]\d\d:\d\d$/.test(utc) ? utc : utc + 'Z');
  try {
    return new Intl.DateTimeFormat(undefined, { timeZone: zone, dateStyle: 'medium', timeStyle: 'short' }).format(instant) + ' · ' + zone;
  } catch { return 'Time zone unavailable'; }
}
