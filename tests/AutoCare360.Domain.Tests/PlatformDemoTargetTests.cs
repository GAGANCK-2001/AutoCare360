using AutoCare360.PlatformDemoValidation;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class PlatformDemoTargetTests
{
    [Fact]
    public void OnlyExplicitFreshRunOnMsiIsAccepted()
    {
        Assert.Equal(PlatformDemoTarget.Catalog, PlatformDemoTarget.CheckArguments(["--create-fresh"], "MSI"));
        Assert.Equal(PlatformDemoTarget.RerunCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-rerun"], "MSI"));
        Assert.Equal(PlatformDemoTarget.PlatformAdminCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-platform-admin"], "MSI"));
        Assert.Equal(PlatformDemoTarget.PlatformActorsCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-platform-actors"], "MSI"));
        Assert.Equal(PlatformDemoTarget.PlatformActorsRerunCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-platform-actors-rerun"], "MSI"));
        Assert.Equal(PlatformDemoTarget.PlatformActorStoreCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-platform-actor-store"], "MSI"));
        Assert.Equal(PlatformDemoTarget.PlatformSessionCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-platform-session"], "MSI"));
        Assert.Equal(PlatformDemoTarget.PlatformTicketCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-platform-ticket"], "MSI"));
        Assert.Equal(PlatformDemoTarget.PlatformSelectionCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-platform-selection"], "MSI"));
        Assert.Equal(PlatformDemoTarget.EmployeeActorCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-employee-actors"], "MSI"));
        Assert.Equal(PlatformDemoTarget.EmployeeActorRerunCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-employee-actors-rerun"], "MSI"));
        Assert.Equal(PlatformDemoTarget.ServiceRequestActorCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-service-request-actors"], "MSI"));
        Assert.Equal(PlatformDemoTarget.PlatformRequestCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-platform-request"], "MSI"));
        Assert.Equal(PlatformDemoTarget.PlatformRequestRaceCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-platform-request-race"], "MSI"));
        Assert.Equal(PlatformDemoTarget.PlatformRequestIsolationCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-platform-request-isolation"], "MSI"));
        Assert.Equal(PlatformDemoTarget.KeycloakRequestCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-keycloak-request"], "MSI"));
        Assert.Equal(PlatformDemoTarget.KeycloakRequestFinalCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-keycloak-request-final"], "MSI"));
        Assert.Equal(PlatformDemoTarget.RepairOrderActorCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-repair-order-actors"], "MSI"));
        Assert.Equal(PlatformDemoTarget.PlatformRepairCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-platform-repair"], "MSI"));
        Assert.Equal(PlatformDemoTarget.PlatformRepairRollbackCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-platform-repair-rollback"], "MSI"));
        Assert.Equal(PlatformDemoTarget.PlatformRepairRaceCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-platform-repair-race"], "MSI"));
        Assert.Equal(PlatformDemoTarget.PlatformCheckInCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-platform-check-in"], "MSI"));
        Assert.Equal(PlatformDemoTarget.KeycloakFinal24Catalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-keycloak-final24"], "MSI"));
        Assert.Equal(PlatformDemoTarget.EstimateActorsCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-estimate-actors"], "MSI"));
        Assert.Equal(PlatformDemoTarget.PlatformEstimateCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-platform-estimate"], "MSI"));
        Assert.Equal(PlatformDemoTarget.PlatformEstimateFinalCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-platform-estimate-final"], "MSI"));
        Assert.Equal(PlatformDemoTarget.KeycloakFinal26Catalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-keycloak-final26"], "MSI"));
        Assert.Equal(PlatformDemoTarget.PlatformEstimateDecisionsCatalog, PlatformDemoTarget.CheckArguments(["--create-fresh", "--catalog-platform-estimate-decisions"], "MSI"));
        foreach (var args in new[] { Array.Empty<string>(), new[] { "--create-fresh", "--reuse" }, new[] { "--catalog", "AutoCare360" }, new[] { "--catalog-rerun" }, new[] { "--create-fresh", "--catalog-rerun", "AutoCare360" } })
            Assert.Throws<InvalidOperationException>(() => PlatformDemoTarget.CheckArguments(args, "MSI"));
        Assert.Throws<InvalidOperationException>(() => PlatformDemoTarget.CheckArguments(["--create-fresh"], "OTHER"));
    }

    [Fact]
    public void FreshCatalogRequiresKnownVisibilityAndAbsence()
    {
        Assert.True(PlatformDemoTarget.CanCreateFresh(1, 0));
        Assert.False(PlatformDemoTarget.CanCreateFresh(1, 1));
        Assert.False(PlatformDemoTarget.CanCreateFresh(0, 0));
        Assert.False(PlatformDemoTarget.CanCreateFresh(null, 0));
        Assert.False(PlatformDemoTarget.CanCreateFresh(1, null));
    }

    [Fact]
    public void ServerInstanceAndExactCatalogMustAllMatch()
    {
        const string db = PlatformDemoTarget.Catalog;
        Assert.True(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, db, db, $"MSI|SQLEXPRESS|{db}"));
        var rerun = PlatformDemoTarget.RerunCatalog;
        Assert.True(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, rerun, rerun, $"MSI|SQLEXPRESS|{rerun}"));
        var platformAdmin = PlatformDemoTarget.PlatformAdminCatalog;
        Assert.True(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, platformAdmin, platformAdmin, $"MSI|SQLEXPRESS|{platformAdmin}"));
        Assert.False(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, platformAdmin, rerun, $"MSI|SQLEXPRESS|{platformAdmin}"));
        var actors = PlatformDemoTarget.PlatformActorsCatalog;
        Assert.True(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, actors, actors, $"MSI|SQLEXPRESS|{actors}"));
        Assert.False(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, actors, rerun, $"MSI|SQLEXPRESS|{actors}"));
        var actorsRerun = PlatformDemoTarget.PlatformActorsRerunCatalog;
        Assert.True(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, actorsRerun, actorsRerun, $"MSI|SQLEXPRESS|{actorsRerun}"));
        Assert.False(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, actorsRerun, actors, $"MSI|SQLEXPRESS|{actorsRerun}"));
        var actorStore = PlatformDemoTarget.PlatformActorStoreCatalog;
        Assert.True(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, actorStore, actorStore, $"MSI|SQLEXPRESS|{actorStore}"));
        Assert.False(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, actorStore, actorsRerun, $"MSI|SQLEXPRESS|{actorStore}"));
        var platformSession = PlatformDemoTarget.PlatformSessionCatalog;
        Assert.True(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, platformSession, platformSession, $"MSI|SQLEXPRESS|{platformSession}"));
        Assert.False(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, platformSession, actorStore, $"MSI|SQLEXPRESS|{platformSession}"));
        var platformTicket = PlatformDemoTarget.PlatformTicketCatalog;
        Assert.True(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, platformTicket, platformTicket, $"MSI|SQLEXPRESS|{platformTicket}"));
        Assert.False(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, platformTicket, platformSession, $"MSI|SQLEXPRESS|{platformTicket}"));
        var platformSelection = PlatformDemoTarget.PlatformSelectionCatalog;
        Assert.True(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, platformSelection, platformSelection, $"MSI|SQLEXPRESS|{platformSelection}"));
        Assert.False(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, platformSelection, platformTicket, $"MSI|SQLEXPRESS|{platformSelection}"));
        var employeeActorRerun = PlatformDemoTarget.EmployeeActorRerunCatalog;
        Assert.True(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, employeeActorRerun, employeeActorRerun, $"MSI|SQLEXPRESS|{employeeActorRerun}"));
        Assert.False(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, employeeActorRerun, platformSelection, $"MSI|SQLEXPRESS|{employeeActorRerun}"));
        var serviceRequestActors = PlatformDemoTarget.ServiceRequestActorCatalog;
        Assert.True(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, serviceRequestActors, serviceRequestActors, $"MSI|SQLEXPRESS|{serviceRequestActors}"));
        Assert.False(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, serviceRequestActors, employeeActorRerun, $"MSI|SQLEXPRESS|{serviceRequestActors}"));
        foreach (var target in new[] { PlatformDemoTarget.PlatformRequestCatalog, PlatformDemoTarget.PlatformRequestRaceCatalog, PlatformDemoTarget.PlatformRequestIsolationCatalog })
        {
            Assert.True(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, target, target, $"MSI|SQLEXPRESS|{target}"));
            Assert.False(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, target, serviceRequestActors, $"MSI|SQLEXPRESS|{target}"));
            Assert.False(PlatformDemoTarget.Matches(@"OTHER\SQLEXPRESS", target, target, $"MSI|SQLEXPRESS|{target}"));
            Assert.Equal($"CREATE DATABASE [{target}]", PlatformDemoTarget.CreateSql(target));
        }
        Assert.False(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, rerun, db, $"MSI|SQLEXPRESS|{rerun}"));
        Assert.False(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, rerun, rerun, $"MSI|SQLEXPRESS|{db}"));
        Assert.True(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, "master", "master", "MSI|SQLEXPRESS|master"));
        foreach (var bad in new[] { "AutoCare360", "AutoCare360_AC004D_Integration", "AutoCare360_AC004D_Rerun_Integration", db + "_other" })
            Assert.False(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, bad, bad, $"MSI|SQLEXPRESS|{bad}"));
        Assert.False(PlatformDemoTarget.Matches(@"OTHER\SQLEXPRESS", db, db, $"MSI|SQLEXPRESS|{db}"));
        Assert.False(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, db, "master", $"MSI|SQLEXPRESS|{db}"));
        Assert.False(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, db, db, $"OTHER|SQLEXPRESS|{db}"));
        Assert.False(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, db, db, $"MSI|OTHER|{db}"));
        Assert.False(PlatformDemoTarget.Matches(PlatformDemoTarget.Server, db, db, null));
        Assert.Equal("CREATE DATABASE [AutoCare360_PlatformDemo_Integration]", PlatformDemoTarget.CreateSql(db));
        Assert.Equal("CREATE DATABASE [AutoCare360_PlatformDemo_Rerun_Integration]", PlatformDemoTarget.CreateSql(rerun));
        Assert.Equal("CREATE DATABASE [AutoCare360_PlatformAdmin_Integration]", PlatformDemoTarget.CreateSql(platformAdmin));
        Assert.Equal("CREATE DATABASE [AutoCare360_PlatformActors_Integration]", PlatformDemoTarget.CreateSql(actors));
        Assert.Equal("CREATE DATABASE [AutoCare360_PlatformActors_Rerun_Integration]", PlatformDemoTarget.CreateSql(actorsRerun));
        Assert.Equal("CREATE DATABASE [AutoCare360_PlatformActorStore_Integration]", PlatformDemoTarget.CreateSql(actorStore));
        Assert.Equal("CREATE DATABASE [AutoCare360_PlatformSession_Integration]", PlatformDemoTarget.CreateSql(platformSession));
        Assert.Equal("CREATE DATABASE [AutoCare360_PlatformTicket_Integration]", PlatformDemoTarget.CreateSql(platformTicket));
        Assert.Equal("CREATE DATABASE [AutoCare360_PlatformSelection_Integration]", PlatformDemoTarget.CreateSql(platformSelection));
        Assert.Equal("CREATE DATABASE [AutoCare360_EmployeeActors_Rerun_Integration]", PlatformDemoTarget.CreateSql(employeeActorRerun));
        Assert.Equal("CREATE DATABASE [AutoCare360_ServiceRequestActors_Integration]", PlatformDemoTarget.CreateSql(serviceRequestActors));
        Assert.Throws<InvalidOperationException>(() => PlatformDemoTarget.CreateSql("AutoCare360"));
    }

    [Fact]
    public void ConnectionConfigurationRejectsAliasesOtherDatabasesAndCredentials()
    {
        const string ok = @"Server=MSI\SQLEXPRESS;Database=AutoCare360_PlatformDemo_Integration;Integrated Security=true;Encrypt=true;TrustServerCertificate=true";
        Assert.True(PlatformDemoTarget.IsConnectionAllowed(ok, PlatformDemoTarget.Catalog));
        var rerun = ok.Replace(PlatformDemoTarget.Catalog, PlatformDemoTarget.RerunCatalog);
        Assert.True(PlatformDemoTarget.IsConnectionAllowed(rerun, PlatformDemoTarget.RerunCatalog));
        var platformAdmin = ok.Replace(PlatformDemoTarget.Catalog, PlatformDemoTarget.PlatformAdminCatalog);
        Assert.True(PlatformDemoTarget.IsConnectionAllowed(platformAdmin, PlatformDemoTarget.PlatformAdminCatalog));
        Assert.False(PlatformDemoTarget.IsConnectionAllowed(platformAdmin, PlatformDemoTarget.RerunCatalog));
        var actors = ok.Replace(PlatformDemoTarget.Catalog, PlatformDemoTarget.PlatformActorsCatalog);
        Assert.True(PlatformDemoTarget.IsConnectionAllowed(actors, PlatformDemoTarget.PlatformActorsCatalog));
        Assert.False(PlatformDemoTarget.IsConnectionAllowed(actors, PlatformDemoTarget.PlatformAdminCatalog));
        var actorsRerun = ok.Replace(PlatformDemoTarget.Catalog, PlatformDemoTarget.PlatformActorsRerunCatalog);
        Assert.True(PlatformDemoTarget.IsConnectionAllowed(actorsRerun, PlatformDemoTarget.PlatformActorsRerunCatalog));
        Assert.False(PlatformDemoTarget.IsConnectionAllowed(actorsRerun, PlatformDemoTarget.PlatformActorsCatalog));
        var actorStore = ok.Replace(PlatformDemoTarget.Catalog, PlatformDemoTarget.PlatformActorStoreCatalog);
        Assert.True(PlatformDemoTarget.IsConnectionAllowed(actorStore, PlatformDemoTarget.PlatformActorStoreCatalog));
        Assert.False(PlatformDemoTarget.IsConnectionAllowed(actorStore, PlatformDemoTarget.PlatformActorsRerunCatalog));
        var platformSession = ok.Replace(PlatformDemoTarget.Catalog, PlatformDemoTarget.PlatformSessionCatalog);
        Assert.True(PlatformDemoTarget.IsConnectionAllowed(platformSession, PlatformDemoTarget.PlatformSessionCatalog));
        Assert.False(PlatformDemoTarget.IsConnectionAllowed(platformSession, PlatformDemoTarget.PlatformActorStoreCatalog));
        var platformTicket = ok.Replace(PlatformDemoTarget.Catalog, PlatformDemoTarget.PlatformTicketCatalog);
        Assert.True(PlatformDemoTarget.IsConnectionAllowed(platformTicket, PlatformDemoTarget.PlatformTicketCatalog));
        Assert.False(PlatformDemoTarget.IsConnectionAllowed(platformTicket, PlatformDemoTarget.PlatformSessionCatalog));
        var platformSelection = ok.Replace(PlatformDemoTarget.Catalog, PlatformDemoTarget.PlatformSelectionCatalog);
        Assert.True(PlatformDemoTarget.IsConnectionAllowed(platformSelection, PlatformDemoTarget.PlatformSelectionCatalog));
        Assert.False(PlatformDemoTarget.IsConnectionAllowed(platformSelection, PlatformDemoTarget.PlatformTicketCatalog));
        var employeeActorRerun = ok.Replace(PlatformDemoTarget.Catalog, PlatformDemoTarget.EmployeeActorRerunCatalog);
        Assert.True(PlatformDemoTarget.IsConnectionAllowed(employeeActorRerun, PlatformDemoTarget.EmployeeActorRerunCatalog));
        Assert.False(PlatformDemoTarget.IsConnectionAllowed(employeeActorRerun, PlatformDemoTarget.PlatformSelectionCatalog));
        var serviceRequestActors = ok.Replace(PlatformDemoTarget.Catalog, PlatformDemoTarget.ServiceRequestActorCatalog);
        Assert.True(PlatformDemoTarget.IsConnectionAllowed(serviceRequestActors, PlatformDemoTarget.ServiceRequestActorCatalog));
        Assert.False(PlatformDemoTarget.IsConnectionAllowed(serviceRequestActors, PlatformDemoTarget.EmployeeActorRerunCatalog));
        foreach (var target in new[] { PlatformDemoTarget.PlatformRequestCatalog, PlatformDemoTarget.PlatformRequestRaceCatalog, PlatformDemoTarget.PlatformRequestIsolationCatalog })
        {
            var connection = ok.Replace(PlatformDemoTarget.Catalog, target);
            Assert.True(PlatformDemoTarget.IsConnectionAllowed(connection, target));
            Assert.False(PlatformDemoTarget.IsConnectionAllowed(connection, PlatformDemoTarget.ServiceRequestActorCatalog));
            Assert.False(PlatformDemoTarget.IsConnectionAllowed(connection.Replace(@"MSI\SQLEXPRESS", @"OTHER\SQLEXPRESS"), target));
        }
        Assert.False(PlatformDemoTarget.IsConnectionAllowed(ok, PlatformDemoTarget.RerunCatalog));
        Assert.False(PlatformDemoTarget.IsConnectionAllowed(rerun, PlatformDemoTarget.Catalog));
        Assert.False(PlatformDemoTarget.IsConnectionAllowed(ok.Replace(@"MSI\SQLEXPRESS", @".\SQLEXPRESS"), PlatformDemoTarget.Catalog));
        Assert.False(PlatformDemoTarget.IsConnectionAllowed(ok.Replace(PlatformDemoTarget.Catalog, "AutoCare360"), PlatformDemoTarget.Catalog));
        Assert.False(PlatformDemoTarget.IsConnectionAllowed(ok.Replace("Integrated Security=true", "User ID=synthetic;Password=synthetic"), PlatformDemoTarget.Catalog));
        Assert.False(PlatformDemoTarget.IsConnectionAllowed(ok + ";AttachDbFilename=C:\\other.mdf", PlatformDemoTarget.Catalog));
        Assert.False(PlatformDemoTarget.IsConnectionAllowed(ok + ";Failover Partner=OTHER", PlatformDemoTarget.Catalog));
        Assert.False(PlatformDemoTarget.IsConnectionAllowed(ok + ";User Instance=true", PlatformDemoTarget.Catalog));
        Assert.False(PlatformDemoTarget.IsConnectionAllowed(ok, "AutoCare360"));
    }
}
