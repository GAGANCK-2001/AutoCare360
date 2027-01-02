namespace AutoCare360.PlatformDemoValidation;

using Microsoft.Data.SqlClient;

internal static class PlatformDemoTarget
{
    internal const string Server = @"MSI\SQLEXPRESS";
    internal const string Catalog = "AutoCare360_PlatformDemo_Integration";
    internal const string RerunCatalog = "AutoCare360_PlatformDemo_Rerun_Integration";
    internal const string PlatformAdminCatalog = "AutoCare360_PlatformAdmin_Integration";
    internal const string PlatformActorsCatalog = "AutoCare360_PlatformActors_Integration";
    internal const string PlatformActorsRerunCatalog = "AutoCare360_PlatformActors_Rerun_Integration";
    internal const string PlatformActorStoreCatalog = "AutoCare360_PlatformActorStore_Integration";
    internal const string PlatformSessionCatalog = "AutoCare360_PlatformSession_Integration";
    internal const string PlatformTicketCatalog = "AutoCare360_PlatformTicket_Integration";
    internal const string PlatformSelectionCatalog = "AutoCare360_PlatformSelection_Integration";
    internal const string EmployeeActorCatalog = "AutoCare360_EmployeeActors_Integration";
    internal const string EmployeeActorRerunCatalog = "AutoCare360_EmployeeActors_Rerun_Integration";
    internal const string ServiceRequestActorCatalog = "AutoCare360_ServiceRequestActors_Integration";
    internal const string PlatformRequestCatalog = "AutoCare360_PlatformRequest_Integration";
    internal const string PlatformRequestRaceCatalog = "AutoCare360_PlatformRequestRace_Integration";
    internal const string PlatformRequestIsolationCatalog = "AutoCare360_PlatformRequestIsolation_Integration";
    internal const string KeycloakRequestCatalog = "AutoCare360_KeycloakRequest_Integration";
    internal const string KeycloakRequestFinalCatalog = "AutoCare360_KeycloakRequestFinal_Integration";
    internal const string RepairOrderActorCatalog = "AutoCare360_RepairOrderActors_Integration";
    internal const string PlatformRepairCatalog = "AutoCare360_PlatformRepair_Integration";
    internal const string PlatformRepairRollbackCatalog = "AutoCare360_PlatformRepairRollback_Integration";
    internal const string PlatformRepairRaceCatalog = "AutoCare360_PlatformRepairRace_Integration";
    internal const string PlatformCheckInCatalog = "AutoCare360_PlatformCheckIn_Integration";
    internal const string KeycloakFinal24Catalog = "AutoCare360_KeycloakFinal24_Integration";
    internal const string EstimateActorsCatalog = "AutoCare360_EstimateActors_Integration";
    internal const string PlatformEstimateCatalog = "AutoCare360_PlatformEstimate_Integration";
    internal const string PlatformEstimateFinalCatalog = "AutoCare360_PlatformEstimateFinal_Integration";
    internal const string KeycloakFinal26Catalog = "AutoCare360_KeycloakFinal26_Integration";
    internal const string PlatformEstimateDecisionsCatalog = "AutoCare360_PlatformEstimateDecisions_Integration";
    internal const string PlatformEstimateRevisionCatalog = "AutoCare360_PlatformEstimateRevision_Integration";
    internal const string PlatformEstimateRevisionRollbackCatalog = "AutoCare360_PlatformEstimateRevisionRollback_Integration";
    internal const string PlatformWorkHistoryCatalog = "AutoCare360_PlatformWorkHistory_Integration";
    internal const string PlatformClaimsCatalog = "AutoCare360_PlatformClaims_Integration";
    internal const string PlatformClaimsHistoryCatalog = "AutoCare360_PlatformClaimsHistory_Integration";
    internal const string PlatformWorkExecutionCatalog = "AutoCare360_PlatformWorkExecution_Integration";
    internal const string PlatformWorkIsolationCatalog = "AutoCare360_PlatformWorkIsolation_Integration";
    internal const string PlatformStockCatalog = "AutoCare360_PlatformStock_Integration";
    internal const string PlatformStockIsolationCatalog = "AutoCare360_PlatformStockIsolation_Integration";
    internal const string PlatformWorkStockCatalog = "AutoCare360_PlatformWorkStock_Integration";
    internal const string PlatformWorkStockFinalCatalog = "AutoCare360_PlatformWorkStockFinal_Integration";
    internal const string PlatformBillingDeliveryCatalog = "AutoCare360_PlatformBillingDelivery_Integration";
    internal const string PlatformBillingDeliveryRerunCatalog = "AutoCare360_PlatformBillingDeliveryRerun_Integration";
    internal const string PlatformBillingIsolationCatalog = "AutoCare360_PlatformBillingIsolation_Integration";
    internal const string PlatformRequestMutationCatalog = "AutoCare360_PlatformRequestMutation_Integration";
    internal const string PlatformGarageReadsCatalog = "AutoCare360_PlatformGarageReads_Integration";
    internal const string PlatformGarageReadsFinalCatalog = "AutoCare360_PlatformGarageReadsFinal_Integration";
    internal const string KeycloakFinal33Catalog = "AutoCare360_KeycloakFinal33_Integration";
    internal const string PlatformReadExpansionCatalog = "AutoCare360_PlatformReadExpansion_Integration";
    internal const string PlatformCustomerVehicleCatalog = "AutoCare360_PlatformCustomerVehicle_Integration";
    internal const string PlatformCustomerVehicleRerunCatalog = "AutoCare360_PlatformCustomerVehicleRerun_Integration";
    internal const string PlatformWorkspaceReadsCatalog = "AutoCare360_PlatformWorkspaceReads_Integration";
    internal const string PlatformHistoryLinkCatalog = "AutoCare360_PlatformHistoryLink_Integration";
    internal const string PlatformHistoryNegativeCatalog = "AutoCare360_PlatformHistoryNegative_Integration";
    internal const string PlatformHistoryImmutableCatalog = "AutoCare360_PlatformHistoryImmutable_Integration";
    internal const string PlatformCleanupCatalog = "AutoCare360_PlatformCleanup_Integration";
    internal const string PlatformHistoryMismatchCatalog = "AutoCare360_PlatformHistoryMismatch_Integration";
    internal const string PlatformHistoryMismatchRerunCatalog = "AutoCare360_PlatformHistoryMismatchRerun_Integration";
    internal const string PlatformDetailReadsCatalog = "AutoCare360_PlatformDetailReads_Integration";
    internal const string PlatformLookupCatalog = "AutoCare360_PlatformLookup_Integration";
    internal const string PlatformEligibilityLookupCatalog = "AutoCare360_PlatformEligibilityLookup_Integration";
    internal const string PlatformStaleTabCatalog = "AutoCare360_PlatformStaleTab_Integration";
    internal const string PlatformStaleTabRerunCatalog = "AutoCare360_PlatformStaleTabRerun_Integration";
    internal const string PlatformClaimUiCatalog = "AutoCare360_PlatformClaimUi_Integration";
    internal const string PlatformClaimUiRerunCatalog = "AutoCare360_PlatformClaimUiRerun_Integration";
    internal static bool CanCreateFresh(int? canViewAllCatalogs, int? exists) => canViewAllCatalogs == 1 && exists == 0;

    internal static string CheckArguments(string[] args, string machine)
    {
        if (!string.Equals(machine, "MSI", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A fresh fixed local platform-demo target is required.");
        return args switch
        {
            ["--create-fresh"] => Catalog,
            ["--create-fresh", "--catalog-rerun"] => RerunCatalog,
            ["--create-fresh", "--catalog-platform-admin"] => PlatformAdminCatalog,
            ["--create-fresh", "--catalog-platform-actors"] => PlatformActorsCatalog,
            ["--create-fresh", "--catalog-platform-actors-rerun"] => PlatformActorsRerunCatalog,
            ["--create-fresh", "--catalog-platform-actor-store"] => PlatformActorStoreCatalog,
            ["--create-fresh", "--catalog-platform-session"] => PlatformSessionCatalog,
            ["--create-fresh", "--catalog-platform-ticket"] => PlatformTicketCatalog,
            ["--create-fresh", "--catalog-platform-selection"] => PlatformSelectionCatalog,
            ["--create-fresh", "--catalog-employee-actors"] => EmployeeActorCatalog,
            ["--create-fresh", "--catalog-employee-actors-rerun"] => EmployeeActorRerunCatalog,
            ["--create-fresh", "--catalog-service-request-actors"] => ServiceRequestActorCatalog,
            ["--create-fresh", "--catalog-platform-request"] => PlatformRequestCatalog,
            ["--create-fresh", "--catalog-platform-request-race"] => PlatformRequestRaceCatalog,
            ["--create-fresh", "--catalog-platform-request-isolation"] => PlatformRequestIsolationCatalog,
            ["--create-fresh", "--catalog-keycloak-request"] => KeycloakRequestCatalog,
            ["--create-fresh", "--catalog-keycloak-request-final"] => KeycloakRequestFinalCatalog,
            ["--create-fresh", "--catalog-repair-order-actors"] => RepairOrderActorCatalog,
            ["--create-fresh", "--catalog-platform-repair"] => PlatformRepairCatalog,
            ["--create-fresh", "--catalog-platform-repair-rollback"] => PlatformRepairRollbackCatalog,
            ["--create-fresh", "--catalog-platform-repair-race"] => PlatformRepairRaceCatalog,
            ["--create-fresh", "--catalog-platform-check-in"] => PlatformCheckInCatalog,
            ["--create-fresh", "--catalog-keycloak-final24"] => KeycloakFinal24Catalog,
            ["--create-fresh", "--catalog-estimate-actors"] => EstimateActorsCatalog,
            ["--create-fresh", "--catalog-platform-estimate"] => PlatformEstimateCatalog,
            ["--create-fresh", "--catalog-platform-estimate-final"] => PlatformEstimateFinalCatalog,
            ["--create-fresh", "--catalog-keycloak-final26"] => KeycloakFinal26Catalog,
            ["--create-fresh", "--catalog-platform-estimate-decisions"] => PlatformEstimateDecisionsCatalog,
            ["--create-fresh", "--catalog-platform-estimate-revision"] => PlatformEstimateRevisionCatalog,
            ["--create-fresh", "--catalog-platform-estimate-revision-rollback"] => PlatformEstimateRevisionRollbackCatalog,
            ["--create-fresh", "--catalog-platform-work-history"] => PlatformWorkHistoryCatalog,
            ["--create-fresh", "--catalog-platform-claims"] => PlatformClaimsCatalog,
            ["--create-fresh", "--catalog-platform-claims-history"] => PlatformClaimsHistoryCatalog,
            ["--create-fresh", "--catalog-platform-work-execution"] => PlatformWorkExecutionCatalog,
            ["--create-fresh", "--catalog-platform-work-isolation"] => PlatformWorkIsolationCatalog,
            ["--create-fresh", "--catalog-platform-stock"] => PlatformStockCatalog,
            ["--create-fresh", "--catalog-platform-stock-isolation"] => PlatformStockIsolationCatalog,
            ["--create-fresh", "--catalog-platform-work-stock"] => PlatformWorkStockCatalog,
            ["--create-fresh", "--catalog-platform-work-stock-final"] => PlatformWorkStockFinalCatalog,
            ["--create-fresh", "--catalog-platform-billing-delivery"] => PlatformBillingDeliveryCatalog,
            ["--create-fresh", "--catalog-platform-billing-delivery-rerun"] => PlatformBillingDeliveryRerunCatalog,
            ["--create-fresh", "--catalog-platform-billing-isolation"] => PlatformBillingIsolationCatalog,
            ["--create-fresh", "--catalog-platform-request-mutation"] => PlatformRequestMutationCatalog,
            ["--create-fresh", "--catalog-platform-garage-reads"] => PlatformGarageReadsCatalog,
            ["--create-fresh", "--catalog-platform-garage-reads-final"] => PlatformGarageReadsFinalCatalog,
            ["--create-fresh", "--catalog-keycloak-final33"] => KeycloakFinal33Catalog,
            ["--create-fresh", "--catalog-platform-read-expansion"] => PlatformReadExpansionCatalog,
            ["--create-fresh", "--catalog-platform-customer-vehicle"] => PlatformCustomerVehicleCatalog,
            ["--create-fresh", "--catalog-platform-customer-vehicle-rerun"] => PlatformCustomerVehicleRerunCatalog,
            ["--create-fresh", "--catalog-platform-workspace-reads"] => PlatformWorkspaceReadsCatalog,
            ["--create-fresh", "--catalog-platform-history-link"] => PlatformHistoryLinkCatalog,
            ["--create-fresh", "--catalog-platform-history-negative"] => PlatformHistoryNegativeCatalog,
            ["--create-fresh", "--catalog-platform-history-immutable"] => PlatformHistoryImmutableCatalog,
            ["--create-fresh", "--catalog-platform-cleanup"] => PlatformCleanupCatalog,
            ["--create-fresh", "--catalog-platform-history-mismatch"] => PlatformHistoryMismatchCatalog,
            ["--create-fresh", "--catalog-platform-history-mismatch-rerun"] => PlatformHistoryMismatchRerunCatalog,
            ["--create-fresh", "--catalog-platform-detail-reads"] => PlatformDetailReadsCatalog,
            ["--create-fresh", "--catalog-platform-lookups"] => PlatformLookupCatalog,
            ["--create-fresh", "--catalog-platform-eligibility-lookups"] => PlatformEligibilityLookupCatalog,
            ["--create-fresh", "--catalog-platform-stale-tab"] => PlatformStaleTabCatalog,
            ["--create-fresh", "--catalog-platform-stale-tab-rerun"] => PlatformStaleTabRerunCatalog,
            ["--create-fresh", "--catalog-platform-claim-ui"] => PlatformClaimUiCatalog,
            ["--create-fresh", "--catalog-platform-claim-ui-rerun"] => PlatformClaimUiRerunCatalog,
            _ => throw new InvalidOperationException("A fresh fixed local platform-demo target is required.")
        };
    }

    internal static string CreateSql(string catalog) => catalog switch
    {
        Catalog => "CREATE DATABASE [AutoCare360_PlatformDemo_Integration]",
        RerunCatalog => "CREATE DATABASE [AutoCare360_PlatformDemo_Rerun_Integration]",
        PlatformAdminCatalog => "CREATE DATABASE [AutoCare360_PlatformAdmin_Integration]",
        PlatformActorsCatalog => "CREATE DATABASE [AutoCare360_PlatformActors_Integration]",
        PlatformActorsRerunCatalog => "CREATE DATABASE [AutoCare360_PlatformActors_Rerun_Integration]",
        PlatformActorStoreCatalog => "CREATE DATABASE [AutoCare360_PlatformActorStore_Integration]",
        PlatformSessionCatalog => "CREATE DATABASE [AutoCare360_PlatformSession_Integration]",
        PlatformTicketCatalog => "CREATE DATABASE [AutoCare360_PlatformTicket_Integration]",
        PlatformSelectionCatalog => "CREATE DATABASE [AutoCare360_PlatformSelection_Integration]",
        EmployeeActorCatalog => "CREATE DATABASE [AutoCare360_EmployeeActors_Integration]",
        EmployeeActorRerunCatalog => "CREATE DATABASE [AutoCare360_EmployeeActors_Rerun_Integration]",
        ServiceRequestActorCatalog => "CREATE DATABASE [AutoCare360_ServiceRequestActors_Integration]",
        PlatformRequestCatalog => "CREATE DATABASE [AutoCare360_PlatformRequest_Integration]",
        PlatformRequestRaceCatalog => "CREATE DATABASE [AutoCare360_PlatformRequestRace_Integration]",
        PlatformRequestIsolationCatalog => "CREATE DATABASE [AutoCare360_PlatformRequestIsolation_Integration]",
        KeycloakRequestCatalog => "CREATE DATABASE [AutoCare360_KeycloakRequest_Integration]",
        KeycloakRequestFinalCatalog => "CREATE DATABASE [AutoCare360_KeycloakRequestFinal_Integration]",
        RepairOrderActorCatalog => "CREATE DATABASE [AutoCare360_RepairOrderActors_Integration]",
        PlatformRepairCatalog => "CREATE DATABASE [AutoCare360_PlatformRepair_Integration]",
        PlatformRepairRollbackCatalog => "CREATE DATABASE [AutoCare360_PlatformRepairRollback_Integration]",
        PlatformRepairRaceCatalog => "CREATE DATABASE [AutoCare360_PlatformRepairRace_Integration]",
        PlatformCheckInCatalog => "CREATE DATABASE [AutoCare360_PlatformCheckIn_Integration]",
        KeycloakFinal24Catalog => "CREATE DATABASE [AutoCare360_KeycloakFinal24_Integration]",
        EstimateActorsCatalog => "CREATE DATABASE [AutoCare360_EstimateActors_Integration]",
        PlatformEstimateCatalog => "CREATE DATABASE [AutoCare360_PlatformEstimate_Integration]",
        PlatformEstimateFinalCatalog => "CREATE DATABASE [AutoCare360_PlatformEstimateFinal_Integration]",
        KeycloakFinal26Catalog => "CREATE DATABASE [AutoCare360_KeycloakFinal26_Integration]",
        PlatformEstimateDecisionsCatalog => "CREATE DATABASE [AutoCare360_PlatformEstimateDecisions_Integration]",
        PlatformEstimateRevisionCatalog => "CREATE DATABASE [AutoCare360_PlatformEstimateRevision_Integration]",
        PlatformEstimateRevisionRollbackCatalog => "CREATE DATABASE [AutoCare360_PlatformEstimateRevisionRollback_Integration]",
        PlatformWorkHistoryCatalog => "CREATE DATABASE [AutoCare360_PlatformWorkHistory_Integration]",
        PlatformClaimsCatalog => "CREATE DATABASE [AutoCare360_PlatformClaims_Integration]",
        PlatformClaimsHistoryCatalog => "CREATE DATABASE [AutoCare360_PlatformClaimsHistory_Integration]",
        PlatformWorkExecutionCatalog => "CREATE DATABASE [AutoCare360_PlatformWorkExecution_Integration]",
        PlatformWorkIsolationCatalog => "CREATE DATABASE [AutoCare360_PlatformWorkIsolation_Integration]",
        PlatformStockCatalog => "CREATE DATABASE [AutoCare360_PlatformStock_Integration]",
        PlatformStockIsolationCatalog => "CREATE DATABASE [AutoCare360_PlatformStockIsolation_Integration]",
        PlatformWorkStockCatalog => "CREATE DATABASE [AutoCare360_PlatformWorkStock_Integration]",
        PlatformWorkStockFinalCatalog => "CREATE DATABASE [AutoCare360_PlatformWorkStockFinal_Integration]",
        PlatformBillingDeliveryCatalog => "CREATE DATABASE [AutoCare360_PlatformBillingDelivery_Integration]",
        PlatformBillingDeliveryRerunCatalog => "CREATE DATABASE [AutoCare360_PlatformBillingDeliveryRerun_Integration]",
        PlatformBillingIsolationCatalog => "CREATE DATABASE [AutoCare360_PlatformBillingIsolation_Integration]",
        PlatformRequestMutationCatalog => "CREATE DATABASE [AutoCare360_PlatformRequestMutation_Integration]",
        PlatformGarageReadsCatalog => "CREATE DATABASE [AutoCare360_PlatformGarageReads_Integration]",
        PlatformGarageReadsFinalCatalog => "CREATE DATABASE [AutoCare360_PlatformGarageReadsFinal_Integration]",
        KeycloakFinal33Catalog => "CREATE DATABASE [AutoCare360_KeycloakFinal33_Integration]",
        PlatformReadExpansionCatalog => "CREATE DATABASE [AutoCare360_PlatformReadExpansion_Integration]",
        PlatformCustomerVehicleCatalog => "CREATE DATABASE [AutoCare360_PlatformCustomerVehicle_Integration]",
        PlatformCustomerVehicleRerunCatalog => "CREATE DATABASE [AutoCare360_PlatformCustomerVehicleRerun_Integration]",
        PlatformWorkspaceReadsCatalog => "CREATE DATABASE [AutoCare360_PlatformWorkspaceReads_Integration]",
        PlatformHistoryLinkCatalog => "CREATE DATABASE [AutoCare360_PlatformHistoryLink_Integration]",
        PlatformHistoryNegativeCatalog => "CREATE DATABASE [AutoCare360_PlatformHistoryNegative_Integration]",
        PlatformHistoryImmutableCatalog => "CREATE DATABASE [AutoCare360_PlatformHistoryImmutable_Integration]",
        PlatformCleanupCatalog => "CREATE DATABASE [AutoCare360_PlatformCleanup_Integration]",
        PlatformHistoryMismatchCatalog => "CREATE DATABASE [AutoCare360_PlatformHistoryMismatch_Integration]",
        PlatformHistoryMismatchRerunCatalog => "CREATE DATABASE [AutoCare360_PlatformHistoryMismatchRerun_Integration]",
        PlatformDetailReadsCatalog => "CREATE DATABASE [AutoCare360_PlatformDetailReads_Integration]",
        PlatformLookupCatalog => "CREATE DATABASE [AutoCare360_PlatformLookup_Integration]",
        PlatformEligibilityLookupCatalog => "CREATE DATABASE [AutoCare360_PlatformEligibilityLookup_Integration]",
        PlatformStaleTabCatalog => "CREATE DATABASE [AutoCare360_PlatformStaleTab_Integration]",
        PlatformStaleTabRerunCatalog => "CREATE DATABASE [AutoCare360_PlatformStaleTabRerun_Integration]",
        PlatformClaimUiCatalog => "CREATE DATABASE [AutoCare360_PlatformClaimUi_Integration]",
        PlatformClaimUiRerunCatalog => "CREATE DATABASE [AutoCare360_PlatformClaimUiRerun_Integration]",
        _ => throw new InvalidOperationException("Unapproved platform-demo catalog.")
    };

    internal static bool AllowedCatalog(string catalog) => catalog is Catalog or RerunCatalog or PlatformAdminCatalog or PlatformActorsCatalog or PlatformActorsRerunCatalog or PlatformActorStoreCatalog or PlatformSessionCatalog or PlatformTicketCatalog or PlatformSelectionCatalog or EmployeeActorCatalog or EmployeeActorRerunCatalog or ServiceRequestActorCatalog or PlatformRequestCatalog or PlatformRequestRaceCatalog or PlatformRequestIsolationCatalog or KeycloakRequestCatalog or KeycloakRequestFinalCatalog or RepairOrderActorCatalog or PlatformRepairCatalog or PlatformRepairRollbackCatalog or PlatformRepairRaceCatalog or PlatformCheckInCatalog or KeycloakFinal24Catalog or EstimateActorsCatalog or PlatformEstimateCatalog or PlatformEstimateFinalCatalog or KeycloakFinal26Catalog or PlatformEstimateDecisionsCatalog or PlatformEstimateRevisionCatalog or PlatformEstimateRevisionRollbackCatalog or PlatformWorkHistoryCatalog or PlatformClaimsCatalog or PlatformClaimsHistoryCatalog or PlatformWorkExecutionCatalog or PlatformWorkIsolationCatalog or PlatformStockCatalog or PlatformStockIsolationCatalog or PlatformWorkStockCatalog or PlatformWorkStockFinalCatalog or PlatformBillingDeliveryCatalog or PlatformBillingDeliveryRerunCatalog or PlatformBillingIsolationCatalog or PlatformRequestMutationCatalog or PlatformGarageReadsCatalog or PlatformGarageReadsFinalCatalog or KeycloakFinal33Catalog or PlatformReadExpansionCatalog or PlatformCustomerVehicleCatalog or PlatformCustomerVehicleRerunCatalog or PlatformWorkspaceReadsCatalog or PlatformHistoryLinkCatalog or PlatformHistoryNegativeCatalog or PlatformHistoryImmutableCatalog or PlatformCleanupCatalog or PlatformHistoryMismatchCatalog or PlatformHistoryMismatchRerunCatalog or PlatformDetailReadsCatalog or PlatformLookupCatalog or PlatformEligibilityLookupCatalog or PlatformStaleTabCatalog or PlatformStaleTabRerunCatalog or PlatformClaimUiCatalog or PlatformClaimUiRerunCatalog;

    internal static bool Matches(string server, string catalog, string connectionDatabase, string? identity) =>
        string.Equals(server, Server, StringComparison.OrdinalIgnoreCase) &&
        (catalog == "master" || AllowedCatalog(catalog)) && connectionDatabase == catalog &&
        string.Equals(identity, $"MSI|SQLEXPRESS|{catalog}", StringComparison.OrdinalIgnoreCase);

    internal static bool IsConnectionAllowed(string connectionString, string catalog)
    {
        if (catalog != "master" && !AllowedCatalog(catalog)) return false;
        try
        {
            var value = new SqlConnectionStringBuilder(connectionString);
            return string.Equals(value.DataSource, Server, StringComparison.OrdinalIgnoreCase) &&
                value.InitialCatalog == catalog && value.IntegratedSecurity && value.UserID.Length == 0 &&
                value.Password.Length == 0 && value.AttachDBFilename.Length == 0 &&
                value.FailoverPartner.Length == 0 && !value.UserInstance;
        }
        catch (ArgumentException) { return false; }
    }
}
