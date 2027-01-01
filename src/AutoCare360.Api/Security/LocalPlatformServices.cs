using AutoCare360.Application.Users;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;

namespace AutoCare360.Api.Security;

// Composition only: registering these components does not authenticate a
// caller, change the deny-all policy, or enable the SQL-backed cookie.
internal static class LocalPlatformServices
{
    // Explicitly opt-in for the guarded Keycloak host only. The default policy
    // and ticket store remain unchanged for every other host configuration.
    internal static void EnableLocalPlatformWorkspace(this IServiceCollection services)
    {
        services.AddScoped<PlatformAssignmentStore>();
        services.AddScoped<IPlatformAssignmentReader>(sp => sp.GetRequiredService<PlatformAssignmentStore>());
        services.AddScoped<IPlatformAuditSink>(sp => sp.GetRequiredService<PlatformAssignmentStore>());
        services.AddScoped<IAuthorizationHandler>(sp => new PlatformDirectoryAssignmentAuthorization(
            PlatformAuthentication.KeycloakIssuer, sp.GetRequiredService<IPlatformAssignmentReader>(),
            sp.GetRequiredService<IPlatformAuditSink>(), sp.GetRequiredService<TimeProvider>(), requireSuperAdministrator: true));
        services.AddAuthorization(options => options.AddPolicy("platform.garages.read", policy => policy
            .AddAuthenticationSchemes(PlatformAuthentication.CookieScheme)
            .RequireAuthenticatedUser()
            .RequireAssertion(context => context.Resource is HttpContext http &&
                http.Items[DatabaseBoundPlatformTicketStore.Current] is DatabaseBoundPlatformTicketStore.BoundSession)
            .AddRequirements(new PlatformDirectoryAssignmentRequirement())));
        // Resolve the singleton through options DI; never build a second container.
        services.AddOptions<CookieAuthenticationOptions>(PlatformAuthentication.CookieScheme)
            .PostConfigure<DatabaseBoundPlatformTicketStore>((options, store) => options.SessionStore = store);
    }
    internal static void AddLocalPlatformWorkspace(this IServiceCollection services)
    {
        services.AddScoped<PlatformGarageSelectionStore>();
        services.AddSingleton<IPlatformGarageSelectionStore, ScopedSelectionStore>();
        services.AddSingleton<PlatformGarageSelectionCoordinator>();
        services.AddScoped<PlatformSessionStateStore>();
        services.AddSingleton<IPlatformTicketSessionState, ScopedTicketSessionState>();
        // Registration alone does not install this store into cookie options.
        services.AddSingleton<DatabaseBoundPlatformTicketStore>();
        services.AddScoped<PlatformServiceRequestCreator>();
        services.AddScoped<PlatformServiceRequestMutation>();
        services.AddScoped<PlatformServiceRequestCheckIn>();
        services.AddScoped<PlatformRepairOrderConverter>();
        services.AddScoped<PlatformGarageReadBoundary>();
        services.AddScoped<PlatformEstimateOperations>();
        services.AddScoped<PlatformClaimOperations>();
        services.AddScoped<PlatformWorkOperations>();
        services.AddScoped<PlatformStockOperations>();
        services.AddScoped<PlatformBillingOperations>();
        services.AddScoped<PlatformDeliveryOperations>();
        services.AddScoped<PlatformCustomerVehicleOperations>();
    }

    private sealed class ScopedTicketSessionState(IServiceScopeFactory scopes) : IPlatformTicketSessionState
    {
        public async Task<(Guid Id, string Revision)> CreateForTicketAsync(PlatformIdentityKey identity, string trustedIssuer,
            DateTimeOffset ticketExpiresAt, Guid correlationId, TimeProvider clock, CancellationToken ct)
        {
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<PlatformSessionStateStore>()
                .CreateForTicketAsync(identity, trustedIssuer, ticketExpiresAt, correlationId, clock, ct);
        }

        public async Task<(string Revision, DateTimeOffset ExpiresAt)?> FindLiveAsync(Guid id, PlatformIdentityKey identity,
            TimeProvider clock, CancellationToken ct)
        {
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<PlatformSessionStateStore>().FindLiveAsync(id, identity, clock, ct);
        }

        public async Task<bool> RevokeAsync(Guid id, string expectedRevision, Guid correlationId, TimeProvider clock, CancellationToken ct)
        {
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<PlatformSessionStateStore>()
                .RevokeAsync(id, expectedRevision, correlationId, clock, ct);
        }
    }

    // The coordinator and its per-session gates must be shared across requests;
    // database options and stores retain the host's scoped lifetime and guards.
    private sealed class ScopedSelectionStore(IServiceScopeFactory scopes) : IPlatformGarageSelectionStore
    {
        public async Task<PlatformGarageSelection?> SelectAsync(Guid sessionId, PlatformIdentityKey identity,
            Guid garageId, Guid correlationId, CancellationToken ct)
        {
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<PlatformGarageSelectionStore>()
                .SelectAsync(sessionId, identity, garageId, correlationId, ct);
        }

        public async Task<bool> IsCurrentAsync(Guid sessionId, PlatformIdentityKey identity,
            PlatformGarageSelection selection, CancellationToken ct)
        {
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<PlatformGarageSelectionStore>()
                .IsCurrentAsync(sessionId, identity, selection, ct);
        }
    }
}
