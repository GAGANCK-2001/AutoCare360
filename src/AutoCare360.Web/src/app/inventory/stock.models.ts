export interface StockPart { id: string; sku: string; description: string; unit: string }
export interface StockLocation { id: string; workshopId: string }
export interface StockBalance { id: string; partId: string; locationId: string; onHand: number; reserved: number; damaged: number; available: number; version: string }
export interface StockReservation { id: string; balanceId: string; orderId: string; quantity: number; released: boolean; version: string }
export interface StockAdjustment { id: string; balanceId: string; delta: number; damaged: boolean; reason: string; requestedBy: string; requestedAtUtc: string; approvedBy: string | null; approvedAtUtc: string | null; version: string }
export interface StockMovement { id: string; balanceId: string; kind: string; quantity: number; actorId: string; atUtc: string; reference: string | null; reservationId: string | null; adjustmentId: string | null }
export interface StockOrder { id: string; orderNumber: string }
export interface StockPage<T> { items: T[]; pageNumber: number; pageSize: number; totalCount: number }
export interface StockResult { part: StockPart | null; location: StockLocation | null; balance: StockBalance | null; reservation: StockReservation | null; adjustment: StockAdjustment | null; movement: StockMovement | null }
