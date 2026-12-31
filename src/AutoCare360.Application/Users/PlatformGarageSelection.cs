namespace AutoCare360.Application.Users;

// Persistence result only. Neither the identity nor the session ID supplied to
// this contract authenticates a caller or authorizes a garage operation.
public sealed record PlatformGarageSelection(Guid GarageId, Guid ActorId, DateTimeOffset SessionExpiresAt);

public interface IPlatformGarageSelectionStore
{
    Task<PlatformGarageSelection?> SelectAsync(Guid sessionId, PlatformIdentityKey identity, Guid garageId,
        Guid correlationId, CancellationToken ct);
    Task<bool> IsCurrentAsync(Guid sessionId, PlatformIdentityKey identity, PlatformGarageSelection selection, CancellationToken ct);
}

public static class PlatformOperationAuditCodes
{
    public const int GarageSelected = 100;
    public const int ServiceRequestCreated = 101;
    public const int ServiceRequestCreateReplayed = 102;
    public const int RepairOrderConverted = 103;
    public const int RepairOrderConversionReplayed = 104;
    public const int ServiceRequestCheckedIn = 105;
    public const int EstimateCreated = 110;
    public const int EstimateCreateReplayed = 111;
    public const int EstimateDrafted = 112;
    public const int EstimateSubmitted = 113;
    public const int EstimateApproved = 114;
    public const int EstimateDeclined = 115;
    public const int EstimateCancelled = 116;
    public const int EstimateRevised = 117;
    public const int EstimateRevisionReplayed = 118;
    public const int ClaimCreated = 120;
    public const int ClaimCreateReplayed = 121;
    public const int ClaimDrafted = 122;
    public const int ClaimSubmitted = 123;
    public const int ClaimAmended = 124;
    public const int ClaimAmendReplayed = 125;
    public const int ClaimReviewed = 126;
    public const int ClaimSelfReviewed = 127;
    public const int ClaimDecided = 128;
    public const int ClaimClosed = 129;
    public const int WorkCreated = 140;
    public const int WorkAssigned = 141;
    public const int WorkAuthorized = 142;
    public const int WorkRevoked = 143;
    public const int WorkStarted = 144;
    public const int WorkPaused = 145;
    public const int WorkResumed = 146;
    public const int WorkTaskCreated = 147;
    public const int WorkTaskCompleted = 148;
    public const int WorkRecorded = 149;
    public const int WorkCorrectionRequested = 150;
    public const int WorkCorrected = 151;
    public const int WorkCompletionRequested = 152;
    public const int WorkInspectionApproved = 153;
    public const int WorkInspectionRejected = 154;
    public const int WorkSelfInspectionApproved = 155;
    public const int WorkSelfInspectionRejected = 156;
    public const int WorkClosed = 157;
    public const int WorkCancelled = 158;
    public const int WorkReplayed = 159;
    public const int StockPartCreated = 180;
    public const int StockReceived = 181;
    public const int StockReserved = 182;
    public const int StockReleased = 183;
    public const int StockAdjustmentRequested = 184;
    public const int StockAdjustmentApproved = 185;
    public const int StockAdjustmentSelfApproved = 186;
    public const int WorkStockIssued = 210;
    public const int WorkStockReturned = 211;
    public const int WorkStockReleased = 212;
    public const int BillingCreated = 250;
    public const int BillingDrafted = 251;
    public const int BillingIssued = 252;
    public const int BillingPayment = 253;
    public const int BillingReversal = 254;
    public const int BillingSelfReversal = 255;
    public const int DeliveryPrepared = 280;
    public const int DeliveryCompleted = 281;
    public const int DeliveryCancelled = 282;
    public const int ServiceRequestUpdated = 300;
    public const int ServiceRequestScheduled = 301;
    public const int ServiceRequestCancelled = 302;
    public const int CustomerCreated = 310;
    public const int CustomerUpdated = 311;
    public const int CustomerDeleted = 312;
    public const int VehicleCreated = 313;
    public const int VehicleUpdated = 314;
    public const int VehicleDeleted = 315;
}
