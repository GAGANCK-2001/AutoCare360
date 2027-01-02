using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Claim = System.Security.Claims.Claim;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AutoCare360.Api.Security;
using AutoCare360.Application.Users;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Application.RepairOrders;
using AutoCare360.Application.Estimates;
using AutoCare360.Application.Claims;
using AutoCare360.Application.WorkExecution;
using AutoCare360.Application.Inventory;
using AutoCare360.Application.Billing;
using AutoCare360.Application.Delivery;
using AutoCare360.Application.Customers;
using AutoCare360.Application.Vehicles;
using AutoCare360.Domain.Claims;
using AutoCare360.Domain.Estimates;
using AutoCare360.Domain.Vehicles;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Users;
using AutoCare360.Domain.WorkExecution;
using AutoCare360.Domain.Inventory;
using AutoCare360.Domain.Billing;
using AutoCare360.Domain.Delivery;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using AutoCare360.Infrastructure.Security;
using AutoCare360.KeycloakSqlDemo;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace AutoCare360.PlatformDemoValidation;

// TestServer and synthetic provider only; no production registration or real account.
internal static class TicketBindingChecks
{
    private const string Subject = "synthetic-oidc-ticket-subject";
    private const string Issuer = PlatformAuthentication.KeycloakIssuer;

    internal static async Task RunAsync(Factory factory, DbContextOptions<AutoCare360DbContext> dbOptions,
        SyntheticFixtures fixtures, PlatformAssignmentStore assignments, ServiceRequestMigrationChecks.Fixture historical,
        ServiceRequestWriteFault writeFault)
    {
        var southVehicle = new Vehicle(fixtures.South.Id, fixtures.SouthCustomer.Id, "SYNTH-SOUTH-001", "Synthetic", "South", 2020);
        await using (var south = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.South.Id)))
        {
            south.Vehicles.Add(southVehicle);
            await south.SaveChangesAsync();
        }
        using var provider = new SyntheticProvider();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["PlatformIdentity:Provider"] = "Keycloak", ["PlatformIdentity:ClientId"] = PlatformAuthentication.KeycloakClientId,
            ["PlatformIdentity:ClientSecret"] = "synthetic-test-only-secret"
        });
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.AddLocalPlatformSignIn();
        builder.Services.AddSingleton(new PlatformIdentityKey(Issuer, Subject));
        builder.Services.AddSingleton(new PlatformGarageSelectionCoordinator(
            new PlatformGarageSelectionStore(dbOptions, TimeProvider.System), TimeProvider.System));
        using var connectionProbe = new AutoCare360DbContext(dbOptions);
        var connection = connectionProbe.Database.GetConnectionString()!;
        var guardedOptions = new SqlConnectionStringBuilder(connection).InitialCatalog == KeycloakRequestTarget.Catalog
            ? new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer(connection, sql => sql.MaxBatchSize(1))
                .AddInterceptors(new KeycloakRequestSqlGuard(), new KeycloakRequestCommandGuard(fixtures.North.Id, fixtures.South.Id), writeFault).Options
            : dbOptions;
        builder.Services.AddSingleton(new PlatformServiceRequestCreator(guardedOptions, TimeProvider.System));
        builder.Services.AddSingleton(new PlatformRepairOrderConverter(dbOptions, TimeProvider.System));
        builder.Services.AddSingleton(new PlatformServiceRequestCheckIn(dbOptions, TimeProvider.System));
        builder.Services.AddSingleton(new PlatformServiceRequestMutation(dbOptions, TimeProvider.System));
        builder.Services.AddSingleton(new PlatformEstimateOperations(dbOptions, TimeProvider.System, new SyntheticPricing()));
        builder.Services.AddSingleton(new PlatformClaimOperations(dbOptions, TimeProvider.System));
        builder.Services.AddSingleton(new PlatformWorkOperations(dbOptions, TimeProvider.System));
        builder.Services.AddSingleton(new PlatformStockOperations(dbOptions, TimeProvider.System));
        builder.Services.AddSingleton(new PlatformBillingOperations(dbOptions, TimeProvider.System, new SyntheticPricing()));
        builder.Services.AddSingleton(new PlatformDeliveryOperations(dbOptions, TimeProvider.System));
        builder.Services.AddSingleton(new PlatformGarageReadBoundary(dbOptions, TimeProvider.System, new SyntheticPricing()));
        builder.Services.AddSingleton(new PlatformCustomerVehicleOperations(dbOptions, TimeProvider.System));
        builder.Services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, SyntheticEmployeeHandler>("EmployeeSession", _ => { });
        builder.Services.AddAuthorization(OperationalAuthorization.AddPolicies);
        builder.Services.PostConfigure<OpenIdConnectOptions>(PlatformAuthentication.OidcScheme, options =>
        {
            options.Authority = null;
            options.Configuration = new OpenIdConnectConfiguration { Issuer = Issuer,
                AuthorizationEndpoint = Issuer + "/protocol/openid-connect/auth", TokenEndpoint = "https://identity.example.test/token" };
            options.Configuration.SigningKeys.Add(provider.Key);
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(options.Configuration);
            options.TokenValidationParameters.ValidIssuer = Issuer;
            options.Backchannel = new HttpClient(provider, disposeHandler: false);
            options.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
        });
        var sessions = new PlatformSessionStateStore(factory);
        builder.Services.PostConfigure<CookieAuthenticationOptions>(PlatformAuthentication.CookieScheme, options =>
            options.SessionStore = new DatabaseBoundPlatformTicketStore(new LocalPlatformTicketStore(TimeProvider.System), sessions, TimeProvider.System));
        await using var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/api/v1/auth/platform/sign-in", () => Results.Challenge(
            new AuthenticationProperties { RedirectUri = "/api/v1/auth/platform/session" }, [PlatformAuthentication.OidcScheme])).AllowAnonymous();
        app.MapGet("/api/v1/auth/platform/session", async (HttpContext http) =>
            (await http.AuthenticateAsync(PlatformAuthentication.CookieScheme)).Succeeded ? Results.Ok() : Results.Unauthorized()).AllowAnonymous();
        // Test-only logout route: antiforgery on the application controller is tested separately.
        app.MapPost("/fixture/logout", async (HttpContext http) => { await http.SignOutAsync(PlatformAuthentication.CookieScheme); return Results.NoContent(); }).AllowAnonymous();
        app.MapGet("/fixture/directory", () => Results.Ok()).RequireAuthorization("platform.garages.read");
        // Test-only routes. Any future browser endpoint must independently enforce CSRF protection.
        app.MapPost("/fixture/select/{garage:guid}", async (HttpContext http, Guid garage, PlatformGarageSelectionCoordinator selection) =>
            await selection.SelectAsync(http, garage, http.RequestAborted) ? Results.NoContent() : Results.StatusCode(403)).AllowAnonymous();
        app.MapGet("/fixture/selected", async (HttpContext http, PlatformGarageSelectionCoordinator selection) =>
            await selection.SelectedGarageAsync(http, http.RequestAborted) is { } garage ? Results.Ok(garage) : Results.NotFound()).AllowAnonymous();
        app.MapGet("/fixture/customers", async (HttpContext http, int page, int size,
            PlatformGarageSelectionCoordinator selection, PlatformGarageReadBoundary reads) =>
        {
            try
            {
                CustomerPage? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    var outcome = await reads.ListCustomersAsync(bound.Id, bound.Identity, chosen,
                        new CustomerListQuery(page, size), Guid.NewGuid(), ct);
                    result = outcome.Value;
                    return outcome.Allowed;
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (CustomerListQueryException) { return Results.StatusCode(400); }
        }).AllowAnonymous();
        app.MapGet("/fixture/vehicles", async (HttpContext http, int page, int size,
            PlatformGarageSelectionCoordinator selection, PlatformGarageReadBoundary reads) =>
        {
            try
            {
                VehiclePage? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    var outcome = await reads.ListVehiclesAsync(bound.Id, bound.Identity, chosen,
                        new VehicleListQuery(page, size), Guid.NewGuid(), ct);
                    result = outcome.Value;
                    return outcome.Allowed;
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (VehicleListQueryException) { return Results.StatusCode(400); }
        }).AllowAnonymous();
        app.MapGet("/fixture/requests", async (HttpContext http, int page, int size,
            PlatformGarageSelectionCoordinator selection, PlatformGarageReadBoundary reads) =>
        {
            try
            {
                ServiceRequestPage? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    var outcome = await reads.ListRequestsAsync(bound.Id, bound.Identity, chosen,
                        new ServiceRequestQuery(page, size), Guid.NewGuid(), ct);
                    result = outcome.Value;
                    return outcome.Allowed;
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (ServiceRequestValidationException) { return Results.StatusCode(400); }
        }).AllowAnonymous();
        app.MapGet("/fixture/workspace-list/{area}", async (HttpContext http, string area, int page, int size,
            PlatformGarageSelectionCoordinator selection, PlatformGarageReadBoundary reads) =>
        {
            try
            {
                object? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    switch (area)
                    {
                        case "orders": { var x = await reads.ListOrdersAsync(bound.Id, bound.Identity, chosen, page, size, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "estimates": { var x = await reads.ListEstimatesAsync(bound.Id, bound.Identity, chosen, page, size, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "claims": { var x = await reads.ListClaimsAsync(bound.Id, bound.Identity, chosen, page, size, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "stock": { var x = await reads.ListStockAsync(bound.Id, bound.Identity, chosen, page, size, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "parts": { var x = await reads.ListPartsAsync(bound.Id, bound.Identity, chosen, page, size, null, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "reservations": { var x = await reads.ListReservationsAsync(bound.Id, bound.Identity, chosen, page, size, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "adjustments": { var x = await reads.ListAdjustmentsAsync(bound.Id, bound.Identity, chosen, page, size, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "stock-history": { var x = await reads.ListStockHistoryAsync(bound.Id, bound.Identity, chosen, page, size, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "technicians": { var x = await reads.ListTechniciansAsync(bound.Id, bound.Identity, chosen, page, size, null, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "stock-location": { var x = await reads.StockLocationAsync(bound.Id, bound.Identity, chosen, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "stock-orders": { var x = await reads.StockOrdersAsync(bound.Id, bound.Identity, chosen, page, size, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "claim-orders": { var x = await reads.ClaimOrdersAsync(bound.Id, bound.Identity, chosen, page, size, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "billing-orders": { var x = await reads.BillingOrdersAsync(bound.Id, bound.Identity, chosen, page, size, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "delivery-sources": { var x = await reads.DeliverySourcesAsync(bound.Id, bound.Identity, chosen, page, size, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "work": { var x = await reads.ListWorkAsync(bound.Id, bound.Identity, chosen, page, size, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "billing": { var x = await reads.ListInvoicesAsync(bound.Id, bound.Identity, chosen, page, size, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "delivery": { var x = await reads.ListDeliveriesAsync(bound.Id, bound.Identity, chosen, page, size, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        default: return false;
                    }
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (ServiceRequestValidationException) { return Results.StatusCode(400); }
            catch (StockValidationException) { return Results.StatusCode(400); }
            catch (BillingValidationException) { return Results.StatusCode(400); }
            catch (DeliveryValidationException) { return Results.StatusCode(400); }
            catch (WorkValidationException) { return Results.StatusCode(400); }
            catch (ClaimValidationException) { return Results.StatusCode(400); }
        }).AllowAnonymous();
        app.MapGet("/fixture/history/{vehicle:guid}", async (HttpContext http, Guid vehicle,
            PlatformGarageSelectionCoordinator selection, PlatformGarageReadBoundary reads) =>
        {
            try
            {
                AutoCare360.Application.ServiceHistory.ServiceHistoryPage? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    var outcome = await reads.ReadHistoryAsync(bound.Id, bound.Identity, chosen, vehicle, 1, 10, Guid.NewGuid(), ct);
                    result = outcome.Value; return outcome.Allowed;
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (AutoCare360.Application.ServiceHistory.HistoryNotFoundException) { return Results.StatusCode(404); }
        }).AllowAnonymous();
        app.MapGet("/fixture/detail/{area}/{id:guid}", async (HttpContext http, string area, Guid id,
            PlatformGarageSelectionCoordinator selection, PlatformGarageReadBoundary reads) =>
        {
            try
            {
                object? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    switch (area)
                    {
                        case "customer": { var x = await reads.GetCustomerAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "vehicle": { var x = await reads.GetVehicleAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "request": { var x = await reads.GetRequestAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "order": { var x = await reads.GetOrderAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "estimate": { var x = await reads.GetEstimateAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "claim": { var x = await reads.GetClaimAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "claim-approved": { var x = await reads.ClaimApprovedRevisionAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "work": { var x = await reads.GetWorkAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "invoice": { var x = await reads.GetInvoiceAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        case "delivery": { var x = await reads.GetDeliveryAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), ct); result = x.Value; return x.Allowed; }
                        default: return false;
                    }
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (Exception ex) when (ex is CustomerNotFoundException or VehicleNotFoundException or ServiceRequestNotFoundException or
                EstimateNotFoundException or ClaimNotFoundException or WorkNotFoundException or BillingNotFoundException or DeliveryNotFoundException)
            { return Results.StatusCode(404); }
        }).AllowAnonymous();
        app.MapPost("/fixture/customer-write", async (HttpContext http, CustomerWriteFixture command,
            PlatformGarageSelectionCoordinator selection, PlatformCustomerVehicleOperations operations) =>
        {
            try
            {
                CustomerDto? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    if (command.Action == "create")
                    {
                        var outcome = await operations.CreateCustomerAsync(bound.Id, bound.Identity, chosen, command.First, command.Last,
                            command.Email, command.Phone, Guid.NewGuid(), ct);
                        result = outcome.Value; return outcome.Allowed;
                    }
                    if (command.Action == "update")
                    {
                        var outcome = await operations.UpdateCustomerAsync(bound.Id, bound.Identity, chosen, command.Id, command.First, command.Last,
                            command.Email, command.Phone, Guid.NewGuid(), ct);
                        result = outcome.Value; return outcome.Allowed;
                    }
                    if (command.Action == "delete")
                        return (await operations.DeleteCustomerAsync(bound.Id, bound.Identity, chosen, command.Id, Guid.NewGuid(), ct)).Allowed;
                    return false;
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (CustomerNotFoundException) { return Results.StatusCode(404); }
            catch (CustomerEmailConflictException) { return Results.StatusCode(409); }
            catch (CustomerDeletionConflictException) { return Results.StatusCode(409); }
            catch (AutoCare360.Domain.Customers.CustomerValidationException) { return Results.StatusCode(400); }
        }).AllowAnonymous();
        app.MapPost("/fixture/vehicle-write", async (HttpContext http, VehicleWriteFixture command,
            PlatformGarageSelectionCoordinator selection, PlatformCustomerVehicleOperations operations) =>
        {
            try
            {
                VehicleDto? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    if (command.Action == "create")
                    {
                        var outcome = await operations.CreateVehicleAsync(bound.Id, bound.Identity, chosen, command.CustomerId, command.Details, Guid.NewGuid(), ct);
                        result = outcome.Value; return outcome.Allowed;
                    }
                    if (command.Action == "update")
                    {
                        var outcome = await operations.UpdateVehicleAsync(bound.Id, bound.Identity, chosen, command.Id, command.Details, Guid.NewGuid(), ct);
                        result = outcome.Value; return outcome.Allowed;
                    }
                    if (command.Action == "delete")
                        return (await operations.DeleteVehicleAsync(bound.Id, bound.Identity, chosen, command.Id, Guid.NewGuid(), ct)).Allowed;
                    return false;
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (VehicleNotFoundException) { return Results.StatusCode(404); }
            catch (CustomerNotFoundException) { return Results.StatusCode(404); }
            catch (VehicleRegistrationConflictException) { return Results.StatusCode(409); }
            catch (VehicleValidationException) { return Results.StatusCode(400); }
        }).AllowAnonymous();
        app.MapPost("/fixture/service-requests", async (HttpContext http, CreateServiceRequest request,
            PlatformGarageSelectionCoordinator selection, PlatformServiceRequestCreator creator) =>
        {
            try
            {
                ServiceRequestDto? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    result = await creator.CreateAsync(bound.Id, bound.Identity, chosen, request,
                        http.Request.Headers["Idempotency-Key"].ToString(), Guid.NewGuid(), ct);
                    return result is not null;
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (ServiceRequestValidationException) { return Results.StatusCode(400); }
            catch (ServiceRequestConflictException) { return Results.StatusCode(409); }
            catch (ServiceRequestNotFoundException) { return Results.StatusCode(404); }
        }).AllowAnonymous();
        // Test-only HTTP route uses the real workspace path and selection gate.
        app.MapPost("/api/v1/platform/workspace/test-request", async (HttpContext http, CreateServiceRequest request,
            PlatformGarageSelectionCoordinator selection, PlatformServiceRequestCreator creator) =>
        {
            try
            {
                ServiceRequestDto? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    result = await creator.CreateAsync(bound.Id, bound.Identity, chosen, request,
                        http.Request.Headers["Idempotency-Key"].ToString(), Guid.NewGuid(), ct);
                    return result is not null;
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (ServiceRequestValidationException) { return Results.StatusCode(400); }
            catch (ServiceRequestConflictException) { return Results.StatusCode(409); }
            catch (ServiceRequestNotFoundException) { return Results.StatusCode(404); }
        }).AllowAnonymous();
        app.MapPost("/fixture/convert", async (HttpContext http, ConvertFixture request,
            PlatformGarageSelectionCoordinator selection, PlatformRepairOrderConverter converter) =>
        {
            try
            {
                RepairOrderDto? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    result = await converter.ConvertAsync(bound.Id, bound.Identity, chosen, request.Id, request.Version,
                        http.Request.Headers["Idempotency-Key"].ToString(), Guid.NewGuid(), ct);
                    return result is not null;
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (ServiceRequestValidationException) { return Results.StatusCode(400); }
            catch (ServiceRequestConflictException) { return Results.StatusCode(409); }
            catch (ServiceRequestNotFoundException) { return Results.StatusCode(404); }
        }).AllowAnonymous();
        app.MapPost("/fixture/check-in", async (HttpContext http, ConvertFixture request,
            PlatformGarageSelectionCoordinator selection, PlatformServiceRequestCheckIn checkIn) =>
        {
            try
            {
                ServiceRequestDto? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    result = await checkIn.CheckInAsync(bound.Id, bound.Identity, chosen, request.Id, request.Version, Guid.NewGuid(), ct);
                    return result is not null;
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (ServiceRequestValidationException) { return Results.StatusCode(400); }
            catch (ServiceRequestConflictException) { return Results.StatusCode(409); }
            catch (ServiceRequestStateException) { return Results.StatusCode(409); }
            catch (ServiceRequestNotFoundException) { return Results.StatusCode(404); }
        }).AllowAnonymous();
        app.MapPost("/fixture/request-mutate", async (HttpContext http, RequestMutationFixture command,
            PlatformGarageSelectionCoordinator selection, PlatformServiceRequestMutation mutation) =>
        {
            try
            {
                ServiceRequestDto? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    result = await mutation.ExecuteAsync(bound.Id, bound.Identity, chosen, command.Action, command.Id,
                        command.Version, command.Details, command.LocalTime, command.Reason, Guid.NewGuid(), ct);
                    return result is not null;
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (ServiceRequestValidationException) { return Results.StatusCode(400); }
            catch (ServiceRequestConflictException) { return Results.StatusCode(409); }
            catch (ServiceRequestStateException) { return Results.StatusCode(409); }
            catch (ServiceRequestNotFoundException) { return Results.StatusCode(404); }
        }).AllowAnonymous();
        app.MapPost("/fixture/estimate", async (HttpContext http, EstimateCommand command,
            PlatformGarageSelectionCoordinator selection, PlatformEstimateOperations estimates) =>
        {
            try
            {
                EstimateDto? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    result = await estimates.ExecuteAsync(bound.Id, bound.Identity, chosen, command, Guid.NewGuid(), ct);
                    return result is not null;
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (EstimateValidationException) { return Results.StatusCode(400); }
            catch (EstimateConflictException) { return Results.StatusCode(409); }
            catch (EstimateNotFoundException) { return Results.StatusCode(404); }
            catch (EstimatePolicyUnavailableException) { return Results.StatusCode(503); }
        }).AllowAnonymous();
        app.MapPost("/fixture/claim", async (HttpContext http, ClaimCommand command,
            PlatformGarageSelectionCoordinator selection, PlatformClaimOperations claims) =>
        {
            try
            {
                ClaimDto? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    result = await claims.ExecuteAsync(bound.Id, bound.Identity, chosen, command, Guid.NewGuid(), ct);
                    return result is not null;
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (ClaimValidationException) { return Results.StatusCode(400); }
            catch (ClaimConflictException) { return Results.StatusCode(409); }
            catch (ClaimNotFoundException) { return Results.StatusCode(404); }
        }).AllowAnonymous();
        app.MapPost("/fixture/work", async (HttpContext http, WorkCommand command,
            PlatformGarageSelectionCoordinator selection, PlatformWorkOperations work) =>
        {
            try
            {
                WorkDetail? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    result = await work.ExecuteAsync(bound.Id, bound.Identity, chosen, command, Guid.NewGuid(), ct);
                    return result is not null;
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (WorkValidationException) { return Results.StatusCode(400); }
            catch (WorkConflictException) { return Results.StatusCode(409); }
            catch (WorkNotFoundException) { return Results.StatusCode(404); }
        }).AllowAnonymous();
        app.MapPost("/fixture/stock", async (HttpContext http, StockCommand command,
            PlatformGarageSelectionCoordinator selection, PlatformStockOperations stock) =>
        {
            try
            {
                StockResult? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    result = await stock.ExecuteAsync(bound.Id, bound.Identity, chosen, command, Guid.NewGuid(), ct);
                    return result is not null;
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (StockValidationException) { return Results.StatusCode(400); }
            catch (StockConflictException) { return Results.StatusCode(409); }
            catch (StockNotFoundException) { return Results.StatusCode(404); }
        }).AllowAnonymous();
        app.MapPost("/fixture/billing", async (HttpContext http, BillingCommand command,
            PlatformGarageSelectionCoordinator selection, PlatformBillingOperations billing) =>
        {
            try
            {
                InvoiceDto? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    result = await billing.ExecuteAsync(bound.Id, bound.Identity, chosen, command, Guid.NewGuid(), ct);
                    return result is not null;
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (BillingValidationException) { return Results.StatusCode(400); }
            catch (BillingConflictException) { return Results.StatusCode(409); }
            catch (BillingNotFoundException) { return Results.StatusCode(404); }
        }).AllowAnonymous();
        app.MapPost("/fixture/delivery", async (HttpContext http, DeliveryCommand command,
            PlatformGarageSelectionCoordinator selection, PlatformDeliveryOperations delivery) =>
        {
            try
            {
                DeliveryDto? result = null;
                var permitted = await selection.WithSelectedGarageAsync(http, async (bound, chosen, ct) =>
                {
                    result = await delivery.ExecuteAsync(bound.Id, bound.Identity, chosen, command, Guid.NewGuid(), ct);
                    return result is not null;
                }, http.RequestAborted);
                return permitted ? Results.Ok(result) : Results.StatusCode(403);
            }
            catch (DeliveryValidationException) { return Results.StatusCode(400); }
            catch (DeliveryConflictException) { return Results.StatusCode(409); }
            catch (DeliveryNotFoundException) { return Results.StatusCode(404); }
        }).AllowAnonymous();
        await app.StartAsync();
        using var browser = app.GetTestClient();
        browser.BaseAddress = new Uri("https://localhost:55643");

        Program.Stage("invalid OIDC cannot create SQL ticket state");
        provider.Failure = "nonce";
        var invalid = await SignIn(browser, provider);
        Program.Check(invalid.StatusCode == HttpStatusCode.Unauthorized, "invalid OIDC denied");
        await using (var db = factory.CreateDbContext())
            Program.Check(!await db.Set<PlatformSessionRecord>().AnyAsync(x => x.Issuer == Issuer && x.SubjectId == Subject), "invalid OIDC created no session");

        Program.Stage("validated OIDC ticket and SQL session");
        provider.Failure = "";
        var callback = await SignIn(browser, provider);
        Program.Check(callback.StatusCode == HttpStatusCode.Redirect && provider.ObservedCodeVerifier, "valid OIDC and PKCE");
        var cookie = callback.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith(PlatformAuthentication.CookieName + "=", StringComparison.Ordinal)).Split(';')[0];
        Program.Check(await Status(browser, HttpMethod.Get, "/api/v1/auth/platform/session", cookie) == HttpStatusCode.OK, "bound session accepted");
        Program.Check(await Status(browser, HttpMethod.Get, "/fixture/directory", cookie) == HttpStatusCode.Unauthorized, "production directory policy denies");
        PlatformSessionRecord first;
        await using (var db = factory.CreateDbContext())
            first = await db.Set<PlatformSessionRecord>().AsNoTracking().SingleAsync(x => x.Issuer == Issuer && x.SubjectId == Subject);
        using (var forged = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/platform/session"))
        {
            forged.Headers.Add("X-Platform-Session", first.Id.ToString("D"));
            Program.Check((await browser.SendAsync(forged)).StatusCode == HttpStatusCode.Unauthorized, "session ID without cookie denied");
        }
        Program.Stage("authenticated synthetic garage selection and audit");
        Program.Check(await Status(browser, HttpMethod.Post, $"/fixture/select/{fixtures.North.Id}", cookie) == HttpStatusCode.Forbidden,
            "selection denied without super assignment");
        Program.Check(await Status(browser, HttpMethod.Post, $"/fixture/select/{fixtures.North.Id}", "") is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized,
            "selection denied without platform cookie");
        var syntheticIdentity = new PlatformIdentityKey(Issuer, Subject);
        var assignmentId = await assignments.GrantAsync(syntheticIdentity, Issuer, PlatformPermission.SuperAdministrator,
            Guid.NewGuid(), TimeProvider.System, default);
        Program.Check(await Status(browser, HttpMethod.Post, $"/fixture/select/{fixtures.North.Id}", cookie) == HttpStatusCode.NoContent,
            "north selection");
        Program.Check(await Selected(browser, cookie) == fixtures.North.Id, "north selection displayed");
        Program.Check(await Status(browser, HttpMethod.Post, $"/fixture/select/{fixtures.South.Id}", cookie) == HttpStatusCode.NoContent,
            "south selection");
        Program.Check(await Selected(browser, cookie) == fixtures.South.Id, "south selection displayed");
        var southCustomers = await ReadCustomers(browser, 1, 10, cookie);
        Program.Check(southCustomers.Status == HttpStatusCode.OK && southCustomers.Result?.Items.Select(x => x.Id).SequenceEqual([fixtures.SouthCustomer.Id]) == true,
            "platform customer read is south scoped");
        var southVehicles = await ReadPage<VehiclePage>(browser, "/fixture/vehicles?page=1&size=10", cookie);
        Program.Check(southVehicles.Status == HttpStatusCode.OK && southVehicles.Result?.Items.Select(x => x.Id).SequenceEqual([southVehicle.Id]) == true,
            "platform vehicle read is south scoped");
        var southRequests = await ReadPage<ServiceRequestPage>(browser, "/fixture/requests?page=1&size=10", cookie);
        Program.Check(southRequests.Status == HttpStatusCode.OK && southRequests.Result?.TotalCount == 0, "platform request read is south scoped");
        Program.Check(await Status(browser, HttpMethod.Post, $"/fixture/select/{Guid.NewGuid()}", cookie) == HttpStatusCode.Forbidden,
            "unknown garage denied");
        Program.Check(await Status(browser, HttpMethod.Get, "/fixture/selected", cookie) == HttpStatusCode.NotFound,
            "failed switch clears selection");
        Program.Check(await Status(browser, HttpMethod.Post, $"/fixture/select/{fixtures.North.Id}", cookie) == HttpStatusCode.NoContent,
            "north reselected");
        Program.Check((await ReadCustomers(browser, 1, 10, "")).Status == HttpStatusCode.Forbidden, "customer read without cookie denied");
        Program.Check((await ReadCustomers(browser, 0, 10, cookie)).Status == HttpStatusCode.BadRequest, "customer pagination validation");
        var northCustomers = await ReadCustomers(browser, 1, 10, cookie);
        Program.Check(northCustomers.Status == HttpStatusCode.OK && northCustomers.Result?.Items.Select(x => x.Id).SequenceEqual([fixtures.NorthCustomer.Id]) == true &&
            northCustomers.Result.TotalCount == 1, "platform customer read is north scoped");
        var emptyCustomers = await ReadCustomers(browser, 2, 10, cookie);
        Program.Check(emptyCustomers.Status == HttpStatusCode.OK && emptyCustomers.Result?.Items.Count == 0 && emptyCustomers.Result.TotalCount == 1,
            "customer out-of-range page");
        var northVehicles = await ReadPage<VehiclePage>(browser, "/fixture/vehicles?page=1&size=10", cookie);
        Program.Check(northVehicles.Status == HttpStatusCode.OK && northVehicles.Result?.Items.All(x => x.Id != southVehicle.Id) == true &&
            northVehicles.Result.TotalCount == 1, "platform vehicle read is north scoped");
        var northRequests = await ReadPage<ServiceRequestPage>(browser, "/fixture/requests?page=1&size=10", cookie);
        Program.Check(northRequests.Status == HttpStatusCode.OK && northRequests.Result?.Items.Any(x => x.Id == historical.Id) == true,
            "platform request read is north scoped");
        Program.Check((await ReadPage<VehiclePage>(browser, "/fixture/vehicles?page=1&size=101", cookie)).Status == HttpStatusCode.BadRequest &&
            (await ReadPage<ServiceRequestPage>(browser, "/fixture/requests?page=0&size=10", cookie)).Status == HttpStatusCode.BadRequest,
            "platform read pagination validation");
        writeFault.Arm("PlatformOperationAuditEvents");
        var failedRead = await ReadCustomers(browser, 1, 10, cookie);
        Program.Check(failedRead.Status == HttpStatusCode.Forbidden && failedRead.Result is null && writeFault.Injected,
            "customer read denied when audit unavailable");
        writeFault.Disarm();
        Console.WriteLine("SYNTHETIC_PLATFORM_SCOPED_CUSTOMER_READ=PASS");
        var customerCreate = new CustomerWriteFixture("create", Guid.Empty, "Synthetic", "Platform", "platform-customer@example.test", "555-0171");
        Program.Check((await CustomerWrite(browser, customerCreate, "")).Status == HttpStatusCode.Forbidden, "customer write without cookie denied");
        writeFault.Arm("PlatformOperationAuditEvents");
        var failedCustomer = await CustomerWrite(browser, customerCreate, cookie);
        Program.Check(failedCustomer.Status == HttpStatusCode.Forbidden && writeFault.Injected, "customer audit failure injected");
        writeFault.Disarm();
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check(!await scoped.Customers.AnyAsync(x => x.Email == customerCreate.Email), "customer and audit rollback");
        var customerCreated = await CustomerWrite(browser, customerCreate, cookie);
        Program.Check(customerCreated.Status == HttpStatusCode.OK && customerCreated.Result is not null, "platform customer created");
        Program.Check((await CustomerWrite(browser, customerCreate, cookie)).Status == HttpStatusCode.Conflict, "customer duplicate denied");
        var customerUpdate = customerCreate with { Action = "update", Id = customerCreated.Result!.Id, Last = "Updated" };
        var customerUpdated = await CustomerWrite(browser, customerUpdate, cookie);
        Program.Check(customerUpdated.Status == HttpStatusCode.OK && customerUpdated.Result?.LastName == "Updated", "platform customer updated");
        var vehicleDetails = new VehicleDetails("SYNTH-PLATFORM", "Synthetic", "Vehicle", 2024);
        var vehicleCreate = new VehicleWriteFixture("create", Guid.Empty, customerCreated.Result.Id, vehicleDetails);
        Program.Check((await VehicleWrite(browser, vehicleCreate with { Details = vehicleDetails with { RegistrationNumber = new string('X', 21) } }, cookie)).Status == HttpStatusCode.BadRequest,
            "vehicle validation response");
        Program.Check((await VehicleWrite(browser, vehicleCreate with { CustomerId = fixtures.SouthCustomer.Id }, cookie)).Status == HttpStatusCode.NotFound,
            "foreign customer vehicle denied");
        var vehicleCreated = await VehicleWrite(browser, vehicleCreate, cookie);
        Program.Check(vehicleCreated.Status == HttpStatusCode.OK && vehicleCreated.Result?.CustomerId == customerCreated.Result.Id, "platform vehicle created");
        var vehicleUpdated = await VehicleWrite(browser, vehicleCreate with { Action = "update", Id = vehicleCreated.Result!.Id,
            Details = vehicleDetails with { Model = "Updated" } }, cookie);
        Program.Check(vehicleUpdated.Status == HttpStatusCode.OK && vehicleUpdated.Result?.Model == "Updated", "platform vehicle updated");
        Program.Check((await VehicleWrite(browser, vehicleCreate with { Action = "delete", Id = vehicleCreated.Result.Id }, cookie)).Status == HttpStatusCode.OK,
            "platform vehicle deleted");
        Program.Check((await CustomerWrite(browser, customerUpdate with { Action = "delete" }, cookie)).Status == HttpStatusCode.OK,
            "platform customer deleted");
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check(await scoped.Set<PlatformOperationAuditRecord>().CountAsync(x => x.SessionId == first.Id &&
                (x.TargetId == customerCreated.Result.Id || x.TargetId == vehicleCreated.Result.Id) && x.Operation >= 310 && x.Operation <= 315) == 6,
                "customer and vehicle mutation audit attribution");
        Console.WriteLine("SYNTHETIC_PLATFORM_CUSTOMER_VEHICLE_MUTATIONS=PASS");
        Program.Stage("authenticated synthetic service request creation");
        var request = historical.Request with { Details = historical.Request.Details with { ReportedConcerns = "Synthetic platform creation" } };
        var mutationSource = await CreateRequest(browser, request with { Details = request.Details with { ReportedConcerns = "Synthetic mutation source" } },
            "synthetic-platform-request-mutation", cookie);
        Program.Check(mutationSource.Status == HttpStatusCode.OK && mutationSource.Result is not null, "platform mutation setup");
        var updateCommand = new RequestMutationFixture("update", mutationSource.Result!.Id, mutationSource.Result.Version,
            request.Details with { ReportedConcerns = "Synthetic updated concern" }, null, null);
        Program.Check((await MutateRequest(browser, updateCommand, "")).Status == HttpStatusCode.Forbidden, "request update without cookie denied");
        writeFault.Arm("PlatformOperationAuditEvents");
        var failedUpdate = await MutateRequest(browser, updateCommand, cookie);
        Program.Check(failedUpdate.Status == HttpStatusCode.Forbidden && writeFault.Injected, "request update audit failure injected");
        writeFault.Disarm();
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check((await scoped.ServiceRequests.SingleAsync(x => x.Id == mutationSource.Result.Id)).ReportedConcerns == "Synthetic mutation source",
                "request update rollback");
        var updatedRequest = await MutateRequest(browser, updateCommand, cookie);
        Program.Check(updatedRequest.Status == HttpStatusCode.OK && updatedRequest.Result?.UpdatedById == mutationSource.Result.CreatedById &&
            updatedRequest.Result.Details.ReportedConcerns == "Synthetic updated concern", "platform request update actor");
        Program.Check((await MutateRequest(browser, updateCommand, cookie)).Status == HttpStatusCode.Conflict, "stale request update denied");
        var scheduledRequest = await MutateRequest(browser, new RequestMutationFixture("schedule", updatedRequest.Result!.Id, updatedRequest.Result.Version,
            null, DateTime.SpecifyKind(DateTime.UtcNow.AddDays(2), DateTimeKind.Unspecified), null), cookie);
        Program.Check(scheduledRequest.Status == HttpStatusCode.OK && scheduledRequest.Result?.Status == ServiceRequestStatus.Scheduled,
            "platform request scheduling");
        var cancelledRequest = await MutateRequest(browser, new RequestMutationFixture("cancel", scheduledRequest.Result!.Id, scheduledRequest.Result.Version,
            null, null, "Synthetic cancellation"), cookie);
        Program.Check(cancelledRequest.Status == HttpStatusCode.OK && cancelledRequest.Result?.Status == ServiceRequestStatus.Cancelled &&
            cancelledRequest.Result.History.All(x => x.ActorId == mutationSource.Result.CreatedById), "platform request cancellation actor");
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check(await scoped.Set<PlatformOperationAuditRecord>().CountAsync(x => x.TargetId == mutationSource.Result.Id && x.SessionId == first.Id &&
                (x.Operation == PlatformOperationAuditCodes.ServiceRequestUpdated || x.Operation == PlatformOperationAuditCodes.ServiceRequestScheduled ||
                 x.Operation == PlatformOperationAuditCodes.ServiceRequestCancelled)) == 3, "request mutation audits");
        Console.WriteLine("SYNTHETIC_PLATFORM_REQUEST_UPDATE_SCHEDULE_CANCEL=PASS");
        const string key = "synthetic-platform-create-key";
        Program.Check((await CreateRequest(browser, request, key, "")).Status == HttpStatusCode.Forbidden,
            "platform create without cookie denied");
        var created = await CreateRequest(browser, request, key, cookie);
        Program.Check(created.Status == HttpStatusCode.OK && created.Result is not null && created.Result.Id != historical.Id &&
            created.Result.CreatedById != historical.ActorId && created.Result.History.Single().ActorId == created.Result.CreatedById,
            "platform service request actor and history");
        var repeated = await CreateRequest(browser, request, key, cookie);
        Program.Check(repeated.Status == HttpStatusCode.OK && repeated.Result?.Id == created.Result!.Id, "platform create replay");
        var conflict = await CreateRequest(browser, request with { Details = request.Details with { ReportedConcerns = "Different synthetic concern" } }, key, cookie);
        Program.Check(conflict.Status == HttpStatusCode.Conflict, "conflicting replay denied");
        const string expiredKey = "synthetic-expired-replay-key";
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
        {
            scoped.Add(new CreateReplay(fixtures.North.Id, created.Result!.CreatedById, expiredKey, new string('A', 64),
                created.Result.Id, "{}", DateTime.UtcNow.AddMinutes(-1)));
            await scoped.SaveChangesAsync();
        }
        Program.Check((await CreateRequest(browser, request, expiredKey, cookie)).Status == HttpStatusCode.Conflict,
            "expired platform replay cannot be reused");
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check(await scoped.Set<CreateReplay>().AnyAsync(x => x.Key == expiredKey), "expired replay retained");
        var wrongTenant = request with { CustomerId = fixtures.SouthCustomer.Id };
        Program.Check((await CreateRequest(browser, wrongTenant, "synthetic-cross-tenant-key", cookie)).Status == HttpStatusCode.NotFound,
            "cross-garage reference denied");
        var wrongVehicle = request with { VehicleId = southVehicle.Id };
        Program.Check((await CreateRequest(browser, wrongVehicle, "synthetic-cross-vehicle-key", cookie)).Status == HttpStatusCode.NotFound,
            "cross-garage vehicle denied");
        foreach (var table in new[] { "ServiceRequests", "ServiceRequestReplays", "PlatformOperationAuditEvents" })
        {
            var failureKey = "synthetic-failure-" + table;
            writeFault.Arm(table);
            var failure = await CreateRequest(browser, request, failureKey, cookie);
            Program.Check(failure.Status == HttpStatusCode.Forbidden && writeFault.Injected, "injected service request failure");
            writeFault.Disarm();
            await using var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id));
            Program.Check(!await scoped.Set<CreateReplay>().AnyAsync(x => x.Key == failureKey), "failed request replay rolled back");
            Program.Check(await scoped.ServiceRequests.CountAsync(x => x.ReportedConcerns == "Synthetic platform creation") == 1,
                "failed request write rolled back");
        }
        Program.Stage("synthetic platform repair-order conversion");
        Program.Stage("synthetic platform service-request check-in");
        Program.Check((await CheckInRequest(browser, created.Result!.Id, created.Result.Version, "")).Status == HttpStatusCode.Forbidden,
            "check-in without platform cookie denied");
        writeFault.Arm("PlatformOperationAuditEvents");
        var failedCheckIn = await CheckInRequest(browser, created.Result.Id, created.Result.Version, cookie);
        Program.Check(failedCheckIn.Status == HttpStatusCode.Forbidden && writeFault.Injected, "check-in audit failure injected");
        writeFault.Disarm();
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
        {
            var original = await scoped.ServiceRequests.Include(x => x.History).SingleAsync(x => x.Id == created.Result.Id);
            Program.Check(original.Status == ServiceRequestStatus.New && !original.History.Any(x => x.Action == "CheckedIn") &&
                !await scoped.Set<PlatformOperationAuditRecord>().AnyAsync(x => x.TargetId == original.Id && x.Operation == PlatformOperationAuditCodes.ServiceRequestCheckedIn),
                "check-in audit failure rolled back");
        }
        var checkInResult = await CheckInRequest(browser, created.Result.Id, created.Result.Version, cookie);
        Program.Check(checkInResult.Status == HttpStatusCode.OK && checkInResult.Result is not null &&
            checkInResult.Result.UpdatedById == created.Result.CreatedById && checkInResult.Result.History.Any(x => x.Action == "CheckedIn" && x.ActorId == created.Result.CreatedById),
            "platform check-in actor and history");
        var checkedIn = checkInResult.Result!;
        Program.Check((await CheckInRequest(browser, created.Result.Id, created.Result.Version, cookie)).Status == HttpStatusCode.Conflict,
            "stale platform check-in denied");
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check(await scoped.Set<PlatformOperationAuditRecord>().CountAsync(x => x.TargetId == checkedIn.Id && x.SessionId == first.Id &&
                x.ActorId == created.Result.CreatedById && x.Operation == PlatformOperationAuditCodes.ServiceRequestCheckedIn) == 1,
                "platform check-in audit attribution");
        const string conversionKey = "synthetic-platform-conversion-key";
        var converted = await ConvertRequest(browser, checkedIn.Id, checkedIn.Version, conversionKey, cookie);
        Program.Check(converted.Status == HttpStatusCode.OK && converted.Result is not null &&
            converted.Result.SourceRequestId == checkedIn.Id && converted.Result.CreatedById == created.Result!.CreatedById,
            "platform repair order actor");
        var conversionReplay = await ConvertRequest(browser, checkedIn.Id, checkedIn.Version, conversionKey, cookie);
        Program.Check(conversionReplay.Status == HttpStatusCode.OK && conversionReplay.Result?.Id == converted.Result!.Id,
            "platform repair conversion replay");
        Program.Check((await ConvertRequest(browser, checkedIn.Id, Convert.ToBase64String(new byte[8]), conversionKey, cookie)).Status == HttpStatusCode.Conflict,
            "platform repair conversion replay conflict");
        const string expiredConversion = "synthetic-expired-conversion-key";
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
        {
            scoped.Add(new ConversionReplay(fixtures.North.Id, created.Result!.CreatedById, expiredConversion, new string('B', 64),
                converted.Result!.Id, "{}", DateTime.UtcNow.AddMinutes(-1)));
            await scoped.SaveChangesAsync();
        }
        Program.Check((await ConvertRequest(browser, checkedIn.Id, checkedIn.Version, expiredConversion, cookie)).Status == HttpStatusCode.Conflict,
            "expired conversion key cannot be reused");
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check(await scoped.Set<ConversionReplay>().AnyAsync(x => x.Key == expiredConversion), "expired conversion replay retained");
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
        {
            var source = await scoped.ServiceRequests.Include(x => x.History).SingleAsync(x => x.Id == checkedIn.Id);
            var audits = await scoped.Set<PlatformOperationAuditRecord>().AsNoTracking().Where(x => x.TargetId == converted.Result!.Id).ToArrayAsync();
            Program.Check(source.Status == ServiceRequestStatus.Converted && source.History.Any(x => x.Action == "Converted" && x.ActorId == created.Result!.CreatedById) &&
                audits.Length == 2 && audits.All(x => x.SessionId == first.Id && x.ActorId == created.Result!.CreatedById) &&
                audits.Count(x => x.Operation == PlatformOperationAuditCodes.RepairOrderConverted) == 1 &&
                audits.Count(x => x.Operation == PlatformOperationAuditCodes.RepairOrderConversionReplayed) == 1,
                "repair conversion history and audit");
        }
        foreach (var table in new[] { "RepairOrders", "RepairOrderConversionReplays", "PlatformOperationAuditEvents" })
        {
            var setupKey = "synthetic-repair-setup-" + table;
            var setup = await CreateRequest(browser, request with { Details = request.Details with { ReportedConcerns = "Synthetic repair failure " + table } }, setupKey, cookie);
            Program.Check(setup.Status == HttpStatusCode.OK && setup.Result is not null, "repair failure setup");
            var readyResult = await CheckInRequest(browser, setup.Result!.Id, setup.Result.Version, cookie);
            Program.Check(readyResult.Status == HttpStatusCode.OK && readyResult.Result is not null, "repair setup platform check-in");
            var ready = readyResult.Result!;
            var failedKey = "synthetic-repair-failure-" + table;
            writeFault.Arm(table);
            var failure = await ConvertRequest(browser, ready.Id, ready.Version, failedKey, cookie);
            Program.Check(failure.Status == HttpStatusCode.Forbidden && writeFault.Injected, "injected repair conversion failure");
            writeFault.Disarm();
            await using var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id));
            var source = await scoped.ServiceRequests.Include(x => x.History).SingleAsync(x => x.Id == ready.Id);
            Program.Check(source.Status == ServiceRequestStatus.CheckedIn && !source.History.Any(x => x.Action == "Converted") &&
                !await scoped.Set<RepairOrder>().AnyAsync(x => x.SourceRequestId == ready.Id) &&
                !await scoped.Set<ConversionReplay>().AnyAsync(x => x.Key == failedKey) &&
                await scoped.Set<PlatformOperationAuditRecord>().CountAsync(x => x.Operation == PlatformOperationAuditCodes.RepairOrderConverted) == 1,
                "repair conversion rollback");
        }
        Console.WriteLine("SYNTHETIC_PLATFORM_REPAIR_ROLLBACK=PASS");
        Program.Stage("synthetic platform estimate actions");
        var draft = new EstimateDraft([new EstimateLineInput(EstimateLineType.Part, "Synthetic part", 1, 100, 0)]);
        var estimateCommand = new EstimateCommand("create", converted.Result!.Id, null, draft, Key: "synthetic-platform-estimate-key");
        Program.Check((await EstimateRequest(browser, estimateCommand, "")).Status == HttpStatusCode.Forbidden, "estimate without cookie denied");
        var estimate = await EstimateRequest(browser, estimateCommand, cookie);
        Program.Check(estimate.Status == HttpStatusCode.OK && estimate.Result is not null &&
            estimate.Result.RepairOrderId == converted.Result.Id && estimate.Result.History.Single().ActorId == created.Result!.CreatedById,
            "platform estimate actor");
        var estimateReplay = await EstimateRequest(browser, estimateCommand, cookie);
        Program.Check(estimateReplay.Status == HttpStatusCode.OK && estimateReplay.Result?.Id == estimate.Result!.Id, "platform estimate replay");
        const string expiredEstimate = "synthetic-expired-estimate-key";
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
        {
            scoped.Add(new EstimateReplay(fixtures.North.Id, created.Result!.CreatedById, expiredEstimate, new string('C', 64), "{}", DateTime.UtcNow.AddMinutes(-1)));
            await scoped.SaveChangesAsync();
        }
        Program.Check((await EstimateRequest(browser, estimateCommand with { Key = expiredEstimate }, cookie)).Status == HttpStatusCode.Conflict,
            "expired estimate key cannot be reused");
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check(await scoped.Set<EstimateReplay>().AnyAsync(x => x.Key == expiredEstimate), "expired estimate replay retained");
        var changedDraft = new EstimateDraft([new EstimateLineInput(EstimateLineType.Part, "Different synthetic part", 1, 100, 0)]);
        Program.Check((await EstimateRequest(browser, estimateCommand with { Draft = changedDraft }, cookie)).Status == HttpStatusCode.Conflict,
            "platform estimate replay conflict");
        var edited = await EstimateRequest(browser, new EstimateCommand("draft", estimate.Result!.Id, estimate.Result.Version, changedDraft), cookie);
        Program.Check(edited.Status == HttpStatusCode.OK && edited.Result is not null, "platform estimate draft");
        var submitted = await EstimateRequest(browser, new EstimateCommand("submit", edited.Result!.Id, edited.Result.Version, null), cookie);
        Program.Check(submitted.Status == HttpStatusCode.OK && submitted.Result is not null, "platform estimate submit");
        var badConsent = new EstimateCommand("approve", submitted.Result!.Id, submitted.Result.Version, null,
            submitted.Result.CurrentRevision.Id, Evidence: new ConsentEvidence("SYNTHETIC-CONSENT", "InPerson", DateTime.UtcNow.AddDays(-1)));
        Program.Check((await EstimateRequest(browser, badConsent, cookie)).Status == HttpStatusCode.BadRequest,
            "estimate consent predating submission denied");
        var approval = new EstimateCommand("approve", submitted.Result!.Id, submitted.Result.Version, null,
            submitted.Result.CurrentRevision.Id, Evidence: new ConsentEvidence("SYNTHETIC-CONSENT", "InPerson", DateTime.UtcNow));
        var approved = await EstimateRequest(browser, approval, cookie);
        Program.Check(approved.Status == HttpStatusCode.OK && approved.Result?.Status == EstimateStatus.Approved &&
            approved.Result.History.All(x => x.ActorId == created.Result!.CreatedById), "platform estimate approval and attribution");
        var claimCreate = new ClaimCommand("create", converted.Result!.Id, Intake: new ClaimIntake(
            approved.Result!.CurrentRevision.Id, "Synthetic incident", DateOnly.FromDateTime(DateTime.UtcNow), "SYNTHETIC"),
            Key: "synthetic-platform-claim-key");
        Program.Check((await ClaimRequest(browser, claimCreate, "")).Status == HttpStatusCode.Forbidden, "claim without cookie denied");
        var claim = await ClaimRequest(browser, claimCreate, cookie);
        var claimRevision = await ReadPage<EligibleClaimOrder>(browser, $"/fixture/detail/claim-approved/{claim.Result!.Id}", cookie);
        Program.Check(claimRevision.Status == HttpStatusCode.OK && claimRevision.Result?.RevisionId == approved.Result!.CurrentRevision.Id,
            "claim approved revision bound to selected garage");
        await using (var claimAudit = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check(await claimAudit.Set<PlatformOperationAuditRecord>().CountAsync(x => x.Operation == 430 && x.TargetId == claim.Result.Id && x.SessionId == first.Id) == 1,
                "claim approved revision audit bound to claim and session");
        Program.Check(claim.Status == HttpStatusCode.OK && claim.Result is not null &&
            claim.Result.History.Single().ActorId == created.Result!.CreatedById, "platform claim actor");
        var claimReplay = await ClaimRequest(browser, claimCreate, cookie);
        Program.Check(claimReplay.Status == HttpStatusCode.OK && claimReplay.Result?.Id == claim.Result!.Id, "platform claim replay");
        Program.Check((await ClaimRequest(browser, claimCreate with { Intake = claimCreate.Intake! with { Summary = "Different" } }, cookie)).Status == HttpStatusCode.Conflict,
            "platform claim replay conflict");
        var claimSubmit = new ClaimCommand("submit", claim.Result!.Id, claim.Result.Version,
            RevisionId: approved.Result.CurrentRevision.Id, Consent: new DisclosureConsent("SYNTHETIC", "Estimate",
                approved.Result.CurrentRevision.Id, "InPerson", DateTime.UtcNow, "SYNTHETIC-CONSENT"));
        var submittedClaim = await ClaimRequest(browser, claimSubmit, cookie);
        Program.Check(submittedClaim.Status == HttpStatusCode.OK && submittedClaim.Result is not null &&
            submittedClaim.Result.SubmittedById == created.Result!.CreatedById, "platform claim submit actor");
        writeFault.Arm("PlatformOperationAuditEvents");
        var failedReview = await ClaimRequest(browser, new ClaimCommand("review", submittedClaim.Result!.Id, submittedClaim.Result.Version), cookie);
        Program.Check(failedReview.Status == HttpStatusCode.Forbidden && writeFault.Injected, "claim review audit failure injected");
        writeFault.Disarm();
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
        {
            var unchanged = await scoped.Set<InsuranceClaim>().SingleAsync(x => x.Id == submittedClaim.Result.Id);
            Program.Check(unchanged.Status == InsuranceClaimStatus.Submitted && unchanged.ReviewedById is null &&
                !await scoped.Set<PlatformOperationAuditRecord>().AnyAsync(x => x.TargetId == unchanged.Id && x.Operation == PlatformOperationAuditCodes.ClaimSelfReviewed),
                "exceptional claim review and audit rollback");
        }
        var reviewedClaim = await ClaimRequest(browser, new ClaimCommand("review", submittedClaim.Result!.Id, submittedClaim.Result.Version), cookie);
        Program.Check(reviewedClaim.Status == HttpStatusCode.OK && reviewedClaim.Result?.ReviewedById == created.Result!.CreatedById &&
            reviewedClaim.Result.SubmittedById == reviewedClaim.Result.ReviewedById, "same platform actor claim review");
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
        {
            var claimAudits = await scoped.Set<PlatformOperationAuditRecord>().AsNoTracking().Where(x => x.TargetId == claim.Result.Id).ToArrayAsync();
            Program.Check(claimAudits.Length == 5 && claimAudits.All(x => x.ActorId == created.Result!.CreatedById && x.SessionId == first.Id) &&
                new[] { PlatformOperationAuditCodes.ClaimCreated, PlatformOperationAuditCodes.ClaimCreateReplayed,
                    PlatformOperationAuditCodes.ClaimSubmitted, PlatformOperationAuditCodes.ClaimSelfReviewed, 430 }.All(code => claimAudits.Count(x => x.Operation == code) == 1),
                "claim submit and exceptional review audited separately");
        }
        var decidedClaim = await ClaimRequest(browser, new ClaimCommand("decide", reviewedClaim.Result!.Id, reviewedClaim.Result.Version,
            SubmissionId: reviewedClaim.Result.Submissions.Single().Id, Outcome: "Approved", EvidenceReference: "SYNTHETIC-DECISION"), cookie);
        Program.Check(decidedClaim.Status == HttpStatusCode.OK && decidedClaim.Result?.Status == InsuranceClaimStatus.Approved &&
            decidedClaim.Result.Decisions.Single().ActorId == created.Result!.CreatedById, "platform claim decision actor");
        var closedClaim = await ClaimRequest(browser, new ClaimCommand("close", decidedClaim.Result!.Id, decidedClaim.Result.Version,
            Reason: "Synthetic closure"), cookie);
        Program.Check(closedClaim.Status == HttpStatusCode.OK && closedClaim.Result?.Status == InsuranceClaimStatus.Closed,
            "platform claim closure");
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check(await scoped.Set<PlatformOperationAuditRecord>().CountAsync(x => x.TargetId == claim.Result.Id &&
                (x.Operation == PlatformOperationAuditCodes.ClaimDecided || x.Operation == PlatformOperationAuditCodes.ClaimClosed)) == 2,
                "claim decision and closure audited");
        Console.WriteLine("SYNTHETIC_PLATFORM_CLAIM_SELF_REVIEW_AND_REPLAY=PASS");
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
        {
            var audit = await scoped.Set<PlatformOperationAuditRecord>().AsNoTracking().Where(x => x.TargetId == estimate.Result.Id).ToArrayAsync();
            Program.Check(audit.Length == 5 && audit.All(x => x.ActorId == created.Result!.CreatedById && x.SessionId == first.Id) &&
                new[] { PlatformOperationAuditCodes.EstimateCreated, PlatformOperationAuditCodes.EstimateCreateReplayed,
                    PlatformOperationAuditCodes.EstimateDrafted, PlatformOperationAuditCodes.EstimateSubmitted, PlatformOperationAuditCodes.EstimateApproved }
                    .All(code => audit.Count(x => x.Operation == code) == 1), "estimate actions audited");
        }
        Guid executionId;
        Guid technicianId;
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
        {
            var technician = new UserAccount(fixtures.North.Id, "synthetic-platform-work-tech", "Synthetic Technician");
            technician.AssignRole(fixtures.North.Id, "technician");
            technician.Activate(new FrameworkAccountPasswords().Hash(technician, Convert.ToHexString(RandomNumberGenerator.GetBytes(24))));
            scoped.Add(technician);
            await scoped.SaveChangesAsync();
            technicianId = technician.Id;
        }
        var partCommand = new StockCommand("part", Sku: "SYNTH-PLATFORM", Description: "Synthetic part", Unit: "each",
            Key: "synthetic-platform-stock-part");
        Program.Check((await StockRequest(browser, partCommand, "")).Status == HttpStatusCode.Forbidden, "stock without cookie denied");
        var part = await StockRequest(browser, partCommand, cookie);
        Program.Check(part.Status == HttpStatusCode.OK && part.Result?.Part is not null && part.Result.Location is not null, "platform stock part");
        Program.Check((await StockRequest(browser, partCommand, cookie)).Result?.Part?.Id == part.Result!.Part!.Id, "platform stock replay");
        Program.Check((await StockRequest(browser, partCommand with { Description = "Different synthetic part" }, cookie)).Status == HttpStatusCode.Conflict,
            "platform stock replay conflict");
        var receipt = await StockRequest(browser, new StockCommand("receipt", PartId: part.Result!.Part!.Id,
            LocationId: part.Result.Location!.Id, Quantity: 10, Reference: "SYNTHETIC-RECEIPT", Key: "synthetic-platform-stock-receipt"), cookie);
        Program.Check(receipt.Status == HttpStatusCode.OK && receipt.Result?.Balance is not null &&
            receipt.Result.Movement?.ActorId == created.Result!.CreatedById, "platform stock receipt actor");
        var adjust = await StockRequest(browser, new StockCommand("adjust", Id: receipt.Result!.Balance!.Id,
            LocationId: part.Result.Location.Id, Quantity: 1, Reason: "Synthetic adjustment", Version: receipt.Result.Balance.Version,
            Key: "synthetic-platform-stock-adjust"), cookie);
        Program.Check(adjust.Status == HttpStatusCode.OK && adjust.Result?.Adjustment is not null &&
            adjust.Result.Adjustment.RequestedBy == created.Result!.CreatedById, "platform adjustment request actor");
        var employeeAdjustment = new StockAdjustment(fixtures.North.Id, receipt.Result.Balance.Id, 1, false,
            "Synthetic employee adjustment", technicianId, DateTime.UtcNow, receipt.Result.Balance.Version);
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
        {
            scoped.Add(employeeAdjustment);
            await scoped.SaveChangesAsync();
            try { employeeAdjustment.Approve(technicianId, DateTime.UtcNow); Program.Check(false, "employee stock self-approval accepted"); }
            catch (StockConflictException) { }
            var blocked = false;
            try
            {
                await scoped.Database.ExecuteSqlInterpolatedAsync($"UPDATE [StockAdjustments] SET [ApprovedBy] = {technicianId}, [ApprovedActorKind] = {1} WHERE [Id] = {employeeAdjustment.Id}");
            }
            catch (SqlException ex) when (ex.Number == 547) { blocked = true; }
            Program.Check(blocked, "employee stock self-approval SQL constraint");
            blocked = false;
            try
            {
                await scoped.Database.ExecuteSqlInterpolatedAsync($"UPDATE [StockAdjustments] SET [ApprovedBy] = {technicianId}, [ApprovedActorKind] = {2} WHERE [Id] = {employeeAdjustment.Id}");
            }
            catch (SqlException ex) when (ex.Number == 547) { blocked = true; }
            Program.Check(blocked, "employee cannot forge platform actor kind");
        }
        var stockApproval = new StockCommand("approve", Id: adjust.Result!.Adjustment!.Id, LocationId: part.Result.Location.Id,
            Version: adjust.Result.Adjustment.Version, Key: "synthetic-platform-stock-approval");
        writeFault.Arm("PlatformOperationAuditEvents");
        var failedStockApproval = await StockRequest(browser, stockApproval, cookie);
        Program.Check(failedStockApproval.Status == HttpStatusCode.Forbidden && writeFault.Injected, "stock approval audit failure injected");
        writeFault.Disarm();
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check((await scoped.Set<StockAdjustment>().SingleAsync(x => x.Id == adjust.Result.Adjustment.Id)).ApprovedBy is null &&
                !await scoped.Set<StockMovement>().AnyAsync(x => x.AdjustmentId == adjust.Result.Adjustment.Id), "stock self approval audit rollback");
        var approvedStock = await StockRequest(browser, stockApproval, cookie);
        Program.Check(approvedStock.Status == HttpStatusCode.OK && approvedStock.Result?.Adjustment?.ApprovedBy == created.Result!.CreatedById &&
            approvedStock.Result.Adjustment.RequestedBy == approvedStock.Result.Adjustment.ApprovedBy &&
            approvedStock.Result.Movement?.ActorId == created.Result.CreatedById, "platform self-approved stock attribution");
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check(await scoped.Set<PlatformOperationAuditRecord>().CountAsync(x => x.TargetId == adjust.Result.Adjustment.Id &&
                (x.Operation == PlatformOperationAuditCodes.StockAdjustmentRequested || x.Operation == PlatformOperationAuditCodes.StockAdjustmentSelfApproved) &&
                x.ActorId == created.Result!.CreatedById && x.SessionId == first.Id) == 2, "stock request and exceptional approval audits");
        var reserve = await StockRequest(browser, new StockCommand("reserve", Id: approvedStock.Result!.Balance!.Id,
            LocationId: part.Result.Location.Id, OrderId: converted.Result!.Id, Quantity: 2, Version: approvedStock.Result.Balance.Version,
            Key: "synthetic-platform-stock-reserve"), cookie);
        Program.Check(reserve.Status == HttpStatusCode.OK && reserve.Result?.Reservation is not null &&
            reserve.Result.Movement?.ActorId == created.Result!.CreatedById, "platform stock reservation");
        var release = await StockRequest(browser, new StockCommand("release", Id: reserve.Result!.Reservation!.Id,
            LocationId: part.Result.Location.Id, Version: reserve.Result.Reservation.Version, Key: "synthetic-platform-stock-release"), cookie);
        Program.Check(release.Status == HttpStatusCode.OK && release.Result?.Reservation?.Released == true &&
            release.Result.Movement?.ActorId == created.Result!.CreatedById, "platform stock release");
        var workReserve = await StockRequest(browser, new StockCommand("reserve", Id: release.Result!.Balance!.Id,
            LocationId: part.Result.Location.Id, OrderId: converted.Result!.Id, Quantity: 1, Version: release.Result.Balance.Version,
            Key: "synthetic-platform-work-reservation"), cookie);
        Program.Check(workReserve.Status == HttpStatusCode.OK && workReserve.Result?.Reservation is not null, "work stock reservation");
        Console.WriteLine("SYNTHETIC_PLATFORM_STOCK_SELF_APPROVAL=PASS");
        var workCreate = new WorkCommand("create", converted.Result!.Id, null, "synthetic-platform-work-create");
        Program.Check((await WorkRequest(browser, workCreate, "")).Status == HttpStatusCode.Forbidden, "work without cookie denied");
        var workResult = await WorkRequest(browser, workCreate, cookie);
        Program.Check(workResult.Status == HttpStatusCode.OK && workResult.Result is not null &&
            workResult.Result.History.Single().ActorId == created.Result!.CreatedById, "platform work create actor");
        Program.Check((await WorkRequest(browser, workCreate, cookie)).Result?.Execution.Id == workResult.Result!.Execution.Id,
            "platform work create replay");
        executionId = workResult.Result!.Execution.Id;
        async Task<WorkDetail> WorkAction(string action, WorkCommand command)
        {
            var outcome = await WorkRequest(browser, command, cookie);
            Program.Check(outcome.Status == HttpStatusCode.OK && outcome.Result is not null, "platform work " + action);
            return outcome.Result!;
        }
        var work = await WorkAction("assign", new WorkCommand("assign", executionId, workResult.Result.Execution.Version,
            "synthetic-platform-work-assign", TechnicianId: technicianId, Reason: "Synthetic assignment"));
        work = await WorkAction("authorize", new WorkCommand("authorize", executionId, work.Execution.Version,
            "synthetic-platform-work-authorize", RevisionId: approved.Result.CurrentRevision.Id, Reference: "SYNTHETIC-AUTH",
            Method: "InPerson", VerifiedAtUtc: DateTime.UtcNow));
        work = await WorkAction("start", new WorkCommand("start", executionId, work.Execution.Version, "synthetic-platform-work-start"));
        work = await WorkAction("task", new WorkCommand("task", executionId, work.Execution.Version, "synthetic-platform-work-task",
            Text: "Synthetic part work", EstimateLineIndex: 0, PartId: part.Result.Part.Id));
        var issueCommand = new WorkCommand("issue", executionId, work.Execution.Version, "synthetic-platform-work-issue",
            TaskId: work.Tasks.Single().Id, ReservationId: workReserve.Result!.Reservation!.Id, Quantity: 1);
        work = await WorkAction("issue", issueCommand);
        Program.Check((await WorkRequest(browser, issueCommand, cookie)).Result?.Execution.Id == executionId, "work stock issue replay");
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
        {
            var stockEntry = await scoped.Set<WorkStockEntry>().SingleAsync(x => x.ExecutionId == executionId && x.Kind == "issue");
            var movement = await scoped.Set<StockMovement>().SingleAsync(x => x.Id == stockEntry.MovementId);
            Program.Check(stockEntry.ActorId == created.Result!.CreatedById && movement.ActorId == stockEntry.ActorId &&
                await scoped.Set<PlatformOperationAuditRecord>().CountAsync(x => x.TargetId == executionId && x.SessionId == first.Id &&
                    (x.Operation == PlatformOperationAuditCodes.WorkStockIssued || x.Operation == PlatformOperationAuditCodes.WorkStockIssued + 20)) == 2,
                "work stock issue and replay actor audit");
        }
        var issueId = work.Stock.Single(x => x.Kind == "issue").Id;
        work = await WorkAction("return", new WorkCommand("return", executionId, work.Execution.Version,
            "synthetic-platform-work-return", ReservationId: workReserve.Result.Reservation.Id, IssueId: issueId, Quantity: 1));
        string stockVersion;
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            stockVersion = Convert.ToBase64String((await scoped.Set<StockBalance>().SingleAsync(x => x.Id == receipt.Result!.Balance!.Id)).RowVersion);
        var unused = await StockRequest(browser, new StockCommand("reserve", Id: receipt.Result!.Balance!.Id,
            LocationId: part.Result.Location.Id, OrderId: converted.Result.Id, Quantity: 1, Version: stockVersion,
            Key: "synthetic-platform-work-unused-reservation"), cookie);
        Program.Check(unused.Status == HttpStatusCode.OK && unused.Result?.Reservation is not null, "work unused reservation");
        work = await WorkAction("release", new WorkCommand("release", executionId, work.Execution.Version,
            "synthetic-platform-work-release", ReservationId: unused.Result!.Reservation!.Id, Quantity: 1));
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check(await scoped.Set<WorkStockEntry>().CountAsync(x => x.ExecutionId == executionId &&
                x.ActorId == created.Result!.CreatedById && (x.Kind == "return" || x.Kind == "release")) == 2 &&
                await scoped.Set<PlatformOperationAuditRecord>().CountAsync(x => x.TargetId == executionId && x.SessionId == first.Id &&
                    (x.Operation == PlatformOperationAuditCodes.WorkStockReturned || x.Operation == PlatformOperationAuditCodes.WorkStockReleased)) == 2,
                "work stock return and release attribution and audit");
        work = await WorkAction("complete task", new WorkCommand("complete-task", executionId, work.Execution.Version,
            "synthetic-platform-work-complete-task", TaskId: work.Tasks.Single().Id));
        work = await WorkAction("request completion", new WorkCommand("request-completion", executionId, work.Execution.Version,
            "synthetic-platform-work-completion"));
        var inspection = new WorkCommand("inspect-approve", executionId, work.Execution.Version, "synthetic-platform-work-inspection");
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
        await using (var transaction = await scoped.Database.BeginTransactionAsync())
        {
            try
            {
                await new WorkRepository(scoped, new TenantScope(fixtures.North.Id), TimeProvider.System)
                    .ExecuteAsync(inspection with { Key = "synthetic-employee-inspection" }, technicianId, default);
                Program.Check(false, "employee self-inspection accepted");
            }
            catch (WorkConflictException) { }
        }
        writeFault.Arm("PlatformOperationAuditEvents");
        var failedInspection = await WorkRequest(browser, inspection, cookie);
        Program.Check(failedInspection.Status == HttpStatusCode.Forbidden && writeFault.Injected, "work inspection audit failure injected");
        writeFault.Disarm();
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check((await scoped.Set<WorkExecution>().SingleAsync(x => x.Id == executionId)).State == ExecutionState.AwaitingInspection &&
                !await scoped.Set<PlatformOperationAuditRecord>().AnyAsync(x => x.TargetId == executionId && x.Operation == PlatformOperationAuditCodes.WorkSelfInspectionApproved),
                "platform self inspection audit rollback");
        work = await WorkAction("self inspection", inspection);
        Program.Check(work.Execution.State == ExecutionState.Completed && work.Execution.TechnicianId == technicianId &&
            work.History.All(x => x.ActorId == created.Result!.CreatedById), "platform work actor separate from technician");
        var approvedInspectionSequence = work.History.Max(x => x.Sequence);
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check(await scoped.Set<PlatformOperationAuditRecord>().CountAsync(x => x.TargetId == executionId &&
                x.Operation == PlatformOperationAuditCodes.WorkSelfInspectionApproved && x.ActorId == created.Result!.CreatedById && x.SessionId == first.Id &&
                x.RelatedWorkSequence == approvedInspectionSequence) == 1,
                "platform self inspection separately audited");
        Console.WriteLine("SYNTHETIC_PLATFORM_WORK_SELF_INSPECTION=PASS");
        var priorWorkChange = work.History.Max(x => x.Sequence);
        var revisionCommand = new EstimateCommand("revise", approved.Result!.Id, approved.Result.Version, draft,
            Key: "synthetic-platform-revision-key");
        foreach (var table in new[] { "WorkEvents", "EstimateReplays", "PlatformOperationAuditEvents" })
        {
            var failureKey = "synthetic-revision-failure-" + table;
            writeFault.Arm(table);
            var failed = await EstimateRequest(browser, revisionCommand with { Key = failureKey }, cookie);
            Program.Check(failed.Status == HttpStatusCode.Forbidden && writeFault.Injected, "revision failure injected");
            writeFault.Disarm();
            await using var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id));
            var unchanged = await scoped.Set<Estimate>().SingleAsync(x => x.Id == approved.Result.Id);
            var storedWork = await scoped.Set<WorkExecution>().SingleAsync(x => x.Id == executionId);
            Program.Check(unchanged.Status == EstimateStatus.Approved && storedWork.ChangeNumber == priorWorkChange &&
                !await scoped.Set<WorkEvent>().AnyAsync(x => x.ExecutionId == executionId && x.Action == "scope-changed") &&
                !await scoped.Set<EstimateReplay>().AnyAsync(x => x.Key == failureKey) &&
                !await scoped.Set<PlatformOperationAuditRecord>().AnyAsync(x => x.TargetId == approved.Result.Id &&
                    x.Operation == PlatformOperationAuditCodes.EstimateRevised), "revision work replay and audit rollback");
        }
        var revised = await EstimateRequest(browser, revisionCommand, cookie);
        Program.Check(revised.Status == HttpStatusCode.OK && revised.Result is not null &&
            revised.Result.Status == EstimateStatus.Draft && revised.Result.History.Last().ActorId == created.Result!.CreatedById,
            "platform estimate revision actor");
        var revisedReplay = await EstimateRequest(browser, revisionCommand, cookie);
        Program.Check(revisedReplay.Status == HttpStatusCode.OK && revisedReplay.Result?.CurrentRevision.Id == revised.Result!.CurrentRevision.Id,
            "platform estimate revision replay");
        Program.Check((await EstimateRequest(browser, revisionCommand with { Draft = changedDraft }, cookie)).Status == HttpStatusCode.Conflict,
            "platform revision replay conflict");
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
        {
            var workEvent = await scoped.Set<WorkEvent>().SingleAsync(x => x.ExecutionId == executionId && x.Action == "scope-changed");
            var storedWork = await scoped.Set<WorkExecution>().SingleAsync(x => x.Id == executionId);
            var revisionAudit = await scoped.Set<PlatformOperationAuditRecord>().AsNoTracking().Where(x => x.TargetId == approved.Result.Id &&
                (x.Operation == PlatformOperationAuditCodes.EstimateRevised || x.Operation == PlatformOperationAuditCodes.EstimateRevisionReplayed)).ToArrayAsync();
            Program.Check(workEvent.ActorId == created.Result!.CreatedById && workEvent.Action == "scope-changed" &&
                storedWork.AuthorizationId is null && revisionAudit.Length == 2 && revisionAudit.All(x => x.ActorId == workEvent.ActorId && x.SessionId == first.Id),
                "platform revision work event and audit attribution");
        }
        Console.WriteLine("SYNTHETIC_PLATFORM_ESTIMATE_REVISION_AND_REPLAY=PASS");
        Program.Stage("synthetic platform billing and delivery");
        var billingSource = await CreateRequest(browser, request with { Details = request.Details with { ReportedConcerns = "Synthetic billing journey" } },
            "synthetic-billing-source-request", cookie);
        Program.Check(billingSource.Status == HttpStatusCode.OK && billingSource.Result is not null, "billing source request");
        var billingReady = await CheckInRequest(browser, billingSource.Result!.Id, billingSource.Result.Version, cookie);
        Program.Check(billingReady.Status == HttpStatusCode.OK && billingReady.Result is not null, "billing source check-in");
        var billingOrder = await ConvertRequest(browser, billingReady.Result!.Id, billingReady.Result.Version, "synthetic-billing-order-key", cookie);
        Program.Check(billingOrder.Status == HttpStatusCode.OK && billingOrder.Result is not null, "billing source order");
        var billingEstimate = await EstimateRequest(browser, new EstimateCommand("create", billingOrder.Result!.Id, null, draft,
            Key: "synthetic-billing-estimate-key"), cookie);
        Program.Check(billingEstimate.Status == HttpStatusCode.OK && billingEstimate.Result is not null, "billing source estimate");
        var billingSubmitted = await EstimateRequest(browser, new EstimateCommand("submit", billingEstimate.Result!.Id, billingEstimate.Result.Version, null), cookie);
        Program.Check(billingSubmitted.Status == HttpStatusCode.OK && billingSubmitted.Result is not null, "billing source estimate submission");
        var billingApproved = await EstimateRequest(browser, new EstimateCommand("approve", billingSubmitted.Result!.Id,
            billingSubmitted.Result.Version, null, billingSubmitted.Result.CurrentRevision.Id,
            Evidence: new ConsentEvidence("SYNTHETIC-BILLING", "InPerson", DateTime.UtcNow)), cookie);
        Program.Check(billingApproved.Status == HttpStatusCode.OK && billingApproved.Result is not null, "billing source approval");
        string billingStockVersion;
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            billingStockVersion = Convert.ToBase64String((await scoped.Set<StockBalance>().SingleAsync(x => x.Id == receipt.Result!.Balance!.Id)).RowVersion);
        var billingReserve = await StockRequest(browser, new StockCommand("reserve", Id: receipt.Result!.Balance!.Id,
            LocationId: part.Result!.Location!.Id, OrderId: billingOrder.Result.Id, Quantity: 1, Version: billingStockVersion,
            Key: "synthetic-billing-stock-reserve"), cookie);
        Program.Check(billingReserve.Status == HttpStatusCode.OK && billingReserve.Result?.Reservation is not null, "billing source reservation");
        var billingWorkCreated = await WorkRequest(browser, new WorkCommand("create", billingOrder.Result.Id, null, "synthetic-billing-work-create"), cookie);
        Program.Check(billingWorkCreated.Status == HttpStatusCode.OK && billingWorkCreated.Result is not null, "billing source work");
        var billingWorkId = billingWorkCreated.Result!.Execution.Id;
        var billingWork = await WorkAction("billing assign", new WorkCommand("assign", billingWorkId, billingWorkCreated.Result.Execution.Version,
            "synthetic-billing-work-assign", TechnicianId: technicianId, Reason: "Synthetic assignment"));
        billingWork = await WorkAction("billing authorize", new WorkCommand("authorize", billingWorkId, billingWork.Execution.Version,
            "synthetic-billing-work-authorize", RevisionId: billingApproved.Result!.CurrentRevision.Id,
            Reference: "SYNTHETIC-BILLING-AUTH", Method: "InPerson", VerifiedAtUtc: DateTime.UtcNow));
        billingWork = await WorkAction("billing start", new WorkCommand("start", billingWorkId, billingWork.Execution.Version, "synthetic-billing-work-start"));
        billingWork = await WorkAction("billing task", new WorkCommand("task", billingWorkId, billingWork.Execution.Version,
            "synthetic-billing-work-task", Text: "Synthetic part", EstimateLineIndex: 0, PartId: part.Result.Part!.Id));
        billingWork = await WorkAction("billing issue", new WorkCommand("issue", billingWorkId, billingWork.Execution.Version,
            "synthetic-billing-work-issue", TaskId: billingWork.Tasks.Single().Id, ReservationId: billingReserve.Result!.Reservation!.Id, Quantity: 1));
        billingWork = await WorkAction("billing task complete", new WorkCommand("complete-task", billingWorkId, billingWork.Execution.Version,
            "synthetic-billing-work-task-complete", TaskId: billingWork.Tasks.Single().Id));
        billingWork = await WorkAction("billing completion", new WorkCommand("request-completion", billingWorkId, billingWork.Execution.Version,
            "synthetic-billing-work-completion"));
        billingWork = await WorkAction("billing inspection", new WorkCommand("inspect-approve", billingWorkId, billingWork.Execution.Version,
            "synthetic-billing-work-inspection"));
        billingWork = await WorkAction("billing close", new WorkCommand("close", billingWorkId, billingWork.Execution.Version,
            "synthetic-billing-work-close", Reason: "Synthetic completed work"));
        var invoiceCreate = new BillingCommand("create", billingOrder.Result.Id, null, "synthetic-platform-invoice-create",
            RevisionId: billingApproved.Result.CurrentRevision.Id, ExecutionVersion: billingWork.Execution.Version);
        Program.Check((await BillingRequest(browser, invoiceCreate, "")).Status == HttpStatusCode.Forbidden, "billing without cookie denied");
        var invoice = await BillingRequest(browser, invoiceCreate, cookie);
        Program.Check(invoice.Status == HttpStatusCode.OK && invoice.Result is not null &&
            invoice.Result.History.Single().ActorId == created.Result!.CreatedById, "platform invoice actor");
        Program.Check((await BillingRequest(browser, invoiceCreate, cookie)).Result?.Id == invoice.Result!.Id, "platform invoice replay");
        var issued = await BillingRequest(browser, new BillingCommand("issue", invoice.Result!.Id, invoice.Result.Version,
            "synthetic-platform-invoice-issue"), cookie);
        Program.Check(issued.Status == HttpStatusCode.OK && issued.Result?.State == InvoiceState.Issued, "platform invoice issue");
        var paid = await BillingRequest(browser, new BillingCommand("payment", issued.Result!.Id, issued.Result.Version,
            "synthetic-platform-invoice-payment", Amount: issued.Result.Total, Currency: issued.Result.Currency,
            Reference: "SYNTHETIC-PAYMENT-1", Method: "Cash", ReceivedAtUtc: DateTime.UtcNow), cookie);
        Program.Check(paid.Status == HttpStatusCode.OK && paid.Result?.Outstanding == 0, "platform invoice payment");
        Guid paymentId;
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            paymentId = await scoped.Set<Payment>().Where(x => x.InvoiceId == issued.Result.Id).Select(x => x.Id).SingleAsync();
        var reversal = new BillingCommand("reverse", paid.Result!.Id, paid.Result.Version, "synthetic-platform-payment-reverse",
            PaymentId: paymentId, Reason: "Synthetic correction");
        writeFault.Arm("PlatformOperationAuditEvents");
        var failedReversal = await BillingRequest(browser, reversal, cookie);
        Program.Check(failedReversal.Status == HttpStatusCode.Forbidden && writeFault.Injected, "billing reversal audit failure injected");
        writeFault.Disarm();
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check(!await scoped.Set<PaymentReversal>().AnyAsync(x => x.PaymentId == paymentId), "billing reversal audit rollback");
        var reversed = await BillingRequest(browser, reversal, cookie);
        Program.Check(reversed.Status == HttpStatusCode.OK && reversed.Result?.Outstanding == issued.Result.Total, "platform self reversal");
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check(await scoped.Set<PlatformOperationAuditRecord>().CountAsync(x => x.TargetId == invoice.Result.Id &&
                x.Operation == PlatformOperationAuditCodes.BillingSelfReversal && x.ActorId == created.Result!.CreatedById && x.SessionId == first.Id) == 1,
                "billing self reversal audited");
        InvoiceDto employeePaid;
        Guid employeePaymentId;
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
        {
            var employeeBilling = new BillingRepository(scoped, new TenantScope(fixtures.North.Id), TimeProvider.System, new SyntheticPricing());
            await using (var transaction = await scoped.Database.BeginTransactionAsync())
            {
                employeePaid = await employeeBilling.ExecuteAsync(new BillingCommand("payment", reversed.Result!.Id, reversed.Result.Version,
                    "synthetic-employee-payment-key", Amount: reversed.Result.Outstanding, Currency: reversed.Result.Currency,
                    Reference: "SYNTHETIC-EMPLOYEE-PAYMENT", Method: "Cash", ReceivedAtUtc: DateTime.UtcNow), technicianId, default);
                await transaction.CommitAsync();
            }
            employeePaymentId = await scoped.Set<Payment>().Where(x => x.InvoiceId == employeePaid.Id && x.ActorId == technicianId).Select(x => x.Id).SingleAsync();
            await using var deniedTransaction = await scoped.Database.BeginTransactionAsync();
            try
            {
                await employeeBilling.ExecuteAsync(new BillingCommand("reverse", employeePaid.Id, employeePaid.Version,
                    "synthetic-employee-reverse-key", PaymentId: employeePaymentId, Reason: "Synthetic correction"), technicianId, default);
                Program.Check(false, "employee self-reversal accepted");
            }
            catch (BillingConflictException) { }
        }
        var employeePaymentReversed = await BillingRequest(browser, new BillingCommand("reverse", employeePaid.Id, employeePaid.Version,
            "synthetic-platform-reverse-employee", PaymentId: employeePaymentId, Reason: "Synthetic correction"), cookie);
        Program.Check(employeePaymentReversed.Status == HttpStatusCode.OK && employeePaymentReversed.Result is not null,
            "platform reversal of another actor payment");
        var repaid = await BillingRequest(browser, new BillingCommand("payment", employeePaymentReversed.Result!.Id, employeePaymentReversed.Result.Version,
            "synthetic-platform-invoice-repayment", Amount: employeePaymentReversed.Result.Outstanding, Currency: employeePaymentReversed.Result.Currency,
            Reference: "SYNTHETIC-PAYMENT-2", Method: "Cash", ReceivedAtUtc: DateTime.UtcNow), cookie);
        Program.Check(repaid.Status == HttpStatusCode.OK && repaid.Result?.Outstanding == 0, "platform invoice repayment");
        DeliverySource deliverySource;
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            deliverySource = (await new DeliveryRepository(scoped, new TenantScope(fixtures.North.Id), TimeProvider.System).EligibleAsync(1, 100, default))
                .Items.Single(x => x.OrderId == billingOrder.Result.Id);
        var deliveryPrepare = new DeliveryCommand("prepare", billingOrder.Result.Id, null, "synthetic-platform-delivery-prepare", SourceVersion: deliverySource.Version);
        Program.Check((await DeliveryRequest(browser, deliveryPrepare, "")).Status == HttpStatusCode.Forbidden, "delivery without cookie denied");
        var prepared = await DeliveryRequest(browser, deliveryPrepare, cookie);
        Program.Check(prepared.Status == HttpStatusCode.OK && prepared.Result is not null &&
            prepared.Result.History.Single().ActorId == created.Result!.CreatedById, "platform delivery prepare actor");
        Program.Check((await DeliveryRequest(browser, deliveryPrepare, cookie)).Result?.Id == prepared.Result!.Id, "delivery replay");
        var handover = new Handover("Customer", "InPerson", "SYNTHETIC-HANDOVER", DateTime.UtcNow, 42, OdometerUnit.Km,
            "Synthetic condition", ["Keys"]);
        var completeDelivery = new DeliveryCommand("complete", prepared.Result!.Id, prepared.Result.Version,
            "synthetic-platform-delivery-complete", Handover: handover);
        writeFault.Arm("PlatformOperationAuditEvents");
        var failedDelivery = await DeliveryRequest(browser, completeDelivery, cookie);
        Program.Check(failedDelivery.Status == HttpStatusCode.Forbidden && writeFault.Injected, "delivery audit failure injected");
        writeFault.Disarm();
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check((await scoped.Set<VehicleDelivery>().SingleAsync(x => x.Id == prepared.Result.Id)).State == DeliveryState.Ready &&
                !await scoped.Set<DeliveryEvent>().AnyAsync(x => x.DeliveryId == prepared.Result.Id && x.Action == "complete"),
                "delivery and audit rollback");
        var completed = await DeliveryRequest(browser, completeDelivery, cookie);
        Program.Check(completed.Status == HttpStatusCode.OK && completed.Result?.State == DeliveryState.Completed &&
            completed.Result.CompletedBy == created.Result!.CreatedById, "platform delivery completion actor");
        var detailTargets = new (string Area, Guid Id)[] {
            ("customer", fixtures.NorthCustomer.Id), ("vehicle", request.VehicleId), ("request", created.Result!.Id),
            ("order", converted.Result!.Id), ("estimate", approved.Result!.Id), ("claim", claim.Result!.Id),
            ("work", billingWorkId), ("invoice", invoice.Result!.Id), ("delivery", prepared.Result!.Id)
        };
        foreach (var detail in detailTargets)
            Program.Check(await Status(browser, HttpMethod.Get, $"/fixture/detail/{detail.Area}/{detail.Id}", cookie) == HttpStatusCode.OK,
                "selected garage detail " + detail.Area);
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check(await scoped.Set<PlatformOperationAuditRecord>().CountAsync(x => x.SessionId == first.Id &&
                x.ActorId == created.Result!.CreatedById && x.Operation >= 411 && x.Operation <= 419) == detailTargets.Length,
                "selected garage detail audit attribution");
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check(await scoped.Set<PlatformOperationAuditRecord>().CountAsync(x => x.TargetId == prepared.Result.Id && x.SessionId == first.Id &&
                (x.Operation == PlatformOperationAuditCodes.DeliveryPrepared || x.Operation == PlatformOperationAuditCodes.DeliveryPrepared + 10 ||
                 x.Operation == PlatformOperationAuditCodes.DeliveryCompleted)) == 3, "platform delivery action audits");
        foreach (var area in new[] { "orders", "estimates", "claims", "stock", "work", "billing", "delivery" })
        {
            var list = await ReadWorkspace(browser, area, 1, 10, cookie);
            Program.Check(list.Status == HttpStatusCode.OK && list.Count > 0, "north scoped workspace list " + area);
            Program.Check((await ReadWorkspace(browser, area, 0, 10, cookie)).Status == HttpStatusCode.BadRequest,
                "workspace pagination validation " + area);
        }
        foreach (var area in new[] { "parts", "reservations", "adjustments", "stock-history", "technicians" })
        {
            Program.Check((await ReadWorkspace(browser, area, 1, 10, cookie)).Status == HttpStatusCode.OK,
                "north lookup " + area);
            Program.Check((await ReadWorkspace(browser, area, 0, 10, cookie)).Status == HttpStatusCode.BadRequest,
                "lookup pagination validation " + area);
        }
        foreach (var area in new[] { "stock-orders", "claim-orders", "billing-orders", "delivery-sources" })
        {
            Program.Check((await ReadWorkspace(browser, area, 1, 10, cookie)).Status == HttpStatusCode.OK, "north eligible lookup " + area);
            Program.Check((await ReadWorkspace(browser, area, 0, 10, cookie)).Status == HttpStatusCode.BadRequest, "eligible lookup pagination " + area);
        }
        Program.Check(await Status(browser, HttpMethod.Get, "/fixture/workspace-list/stock-location?page=1&size=10", cookie) == HttpStatusCode.OK,
            "north stock location lookup");
        await using (var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id)))
            Program.Check(await scoped.Set<PlatformOperationAuditRecord>().CountAsync(x => x.SessionId == first.Id &&
                x.ActorId == created.Result!.CreatedById && x.Operation >= 420 && x.Operation <= 429) == 10,
                "lookup reads are attributed to the selected garage actor and session");
        var history = await ReadPage<AutoCare360.Application.ServiceHistory.ServiceHistoryPage>(browser,
            $"/fixture/history/{request.VehicleId}", cookie);
        Program.Check(history.Status == HttpStatusCode.OK && history.Result?.Items.Any(x => x.DeliveryId == prepared.Result.Id) == true,
            "platform scoped service history");
        // Inspection audit links are historical records, not mutable state.
        var historyTenant = new TenantScope(fixtures.North.Id);
        Program.Stage("history negative: verify audit immutability");
        await using (var scoped = new AutoCare360DbContext(dbOptions, historyTenant))
        {
            var audit = await scoped.Set<PlatformOperationAuditRecord>().SingleAsync(x => x.TargetId == executionId &&
                x.Operation == PlatformOperationAuditCodes.WorkSelfInspectionApproved);
            audit.RelatedWorkSequence = await scoped.Set<WorkEvent>().Where(x => x.ExecutionId == executionId &&
                x.Sequence != approvedInspectionSequence).Select(x => x.Sequence).FirstAsync();
            var rejected = false;
            try { await scoped.SaveChangesAsync(); }
            catch (InvalidOperationException) { rejected = true; }
            Program.Check(rejected, "inspection audit link is immutable");
        }
        // Test a malformed but FK-valid historical link in a rollback-only
        // synthetic transaction. The actual audit row must remain unchanged.
        await using (var scoped = new AutoCare360DbContext(dbOptions, historyTenant))
        {
            var audit = await scoped.Set<PlatformOperationAuditRecord>().AsNoTracking().SingleAsync(x => x.TargetId == billingWorkId &&
                x.Operation == PlatformOperationAuditCodes.WorkSelfInspectionApproved);
            var originalSequence = audit.RelatedWorkSequence;
            Program.Check(originalSequence is not null, "billing inspection audit link present");
            var alternate = await scoped.Set<WorkEvent>().Where(x => x.ExecutionId == billingWorkId &&
                x.Sequence != originalSequence).Select(x => x.Sequence).FirstAsync();
            await using (var tx = await scoped.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
            {
                var changed = await scoped.Database.ExecuteSqlInterpolatedAsync(
                    $"UPDATE [PlatformOperationAuditEvents] SET [RelatedWorkSequence] = {alternate} WHERE [TenantId] = {fixtures.North.Id} AND [Id] = {audit.Id}");
                Program.Check(changed == 1, "synthetic alternate audit link setup");
                var unlinked = await new ServiceHistoryReader(scoped, historyTenant)
                    .ReadWithinSerializableTransactionAsync(request.VehicleId, 1, 10, default);
                Program.Check(!unlinked.Items.Any(x => x.DeliveryId == prepared.Result.Id),
                    "different work event audit cannot authorize inspection");
                await tx.RollbackAsync();
            }
            Program.Check((await scoped.Set<PlatformOperationAuditRecord>().AsNoTracking().SingleAsync(x => x.Id == audit.Id))
                .RelatedWorkSequence == originalSequence, "inspection audit preserved after negative test");
        }
        Program.Stage("synthetic platform billing and delivery");
        Console.WriteLine("SYNTHETIC_PLATFORM_WORKSPACE_READS=PASS");
        Console.WriteLine("SYNTHETIC_PLATFORM_BILLING_AND_DELIVERY=PASS");
        foreach (var table in new[] { "Estimates", "EstimateReplays", "PlatformOperationAuditEvents" })
        {
            var source = await CreateRequest(browser, request with { Details = request.Details with { ReportedConcerns = "Synthetic estimate failure " + table } },
                "synthetic-estimate-setup-" + table, cookie);
            Program.Check(source.Status == HttpStatusCode.OK && source.Result is not null, "estimate failure request setup");
            var ready = await CheckInRequest(browser, source.Result!.Id, source.Result.Version, cookie);
            Program.Check(ready.Status == HttpStatusCode.OK && ready.Result is not null, "estimate failure check-in setup");
            var order = await ConvertRequest(browser, ready.Result!.Id, ready.Result.Version, "synthetic-estimate-order-" + table, cookie);
            Program.Check(order.Status == HttpStatusCode.OK && order.Result is not null, "estimate failure order setup");
            var failedKey = "synthetic-estimate-failure-" + table;
            writeFault.Arm(table);
            var failed = await EstimateRequest(browser, new EstimateCommand("create", order.Result!.Id, null, draft, Key: failedKey), cookie);
            Program.Check(failed.Status == HttpStatusCode.Forbidden && writeFault.Injected, "injected estimate failure");
            writeFault.Disarm();
            await using var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id));
            Program.Check(!await scoped.Set<Estimate>().AnyAsync(x => x.RepairOrderId == order.Result.Id) &&
                !await scoped.Set<EstimateReplay>().AnyAsync(x => x.Key == failedKey) &&
                await scoped.Set<PlatformOperationAuditRecord>().CountAsync(x => x.Operation == PlatformOperationAuditCodes.EstimateCreated &&
                    x.TargetId == estimate.Result.Id) == 1 &&
                !await scoped.Set<PlatformOperationAuditRecord>().AnyAsync(x => x.Operation == PlatformOperationAuditCodes.EstimateCreated &&
                    !scoped.Set<Estimate>().Any(e => e.Id == x.TargetId)),
                "estimate write replay and audit rollback");
        }
        Console.WriteLine("SYNTHETIC_PLATFORM_ESTIMATE_ROLLBACK=PASS");
        foreach (var action in new[] { "decline", "cancel" })
        {
            var source = await CreateRequest(browser, request with { Details = request.Details with { ReportedConcerns = "Synthetic estimate " + action } },
                "synthetic-estimate-action-" + action, cookie);
            Program.Check(source.Status == HttpStatusCode.OK && source.Result is not null, "estimate action request setup");
            var ready = await CheckInRequest(browser, source.Result!.Id, source.Result.Version, cookie);
            Program.Check(ready.Status == HttpStatusCode.OK && ready.Result is not null, "estimate action check-in setup");
            var order = await ConvertRequest(browser, ready.Result!.Id, ready.Result.Version, "synthetic-action-order-" + action, cookie);
            Program.Check(order.Status == HttpStatusCode.OK && order.Result is not null, "estimate action order setup");
            var opened = await EstimateRequest(browser, new EstimateCommand("create", order.Result!.Id, null, draft,
                Key: "synthetic-estimate-action-key-" + action), cookie);
            Program.Check(opened.Status == HttpStatusCode.OK && opened.Result is not null, "estimate action creation");
            var current = opened.Result!;
            if (action == "decline")
            {
                var submittedAction = await EstimateRequest(browser, new EstimateCommand("submit", current.Id, current.Version, null), cookie);
                Program.Check(submittedAction.Status == HttpStatusCode.OK && submittedAction.Result is not null, "estimate decline submission");
                current = submittedAction.Result!;
            }
            var decision = new EstimateCommand(action, current.Id, current.Version, null,
                action == "decline" ? current.CurrentRevision.Id : null, Reason: "Synthetic reason",
                Evidence: action == "decline" ? new ConsentEvidence("SYNTHETIC-DECLINE", "InPerson", DateTime.UtcNow) : null);
            var outcome = await EstimateRequest(browser, decision, cookie);
            Program.Check(outcome.Status == HttpStatusCode.OK && outcome.Result is not null &&
                outcome.Result.Status == (action == "decline" ? EstimateStatus.Declined : EstimateStatus.Cancelled) &&
                outcome.Result.History.All(x => x.ActorId == created.Result!.CreatedById), "estimate decision actor");
            await using var scoped = new AutoCare360DbContext(dbOptions, new TenantScope(fixtures.North.Id));
            var code = action == "decline" ? PlatformOperationAuditCodes.EstimateDeclined : PlatformOperationAuditCodes.EstimateCancelled;
            Program.Check(await scoped.Set<PlatformOperationAuditRecord>().CountAsync(x => x.TargetId == current.Id && x.SessionId == first.Id &&
                x.ActorId == created.Result!.CreatedById && x.Operation == code) == 1, "estimate decision audit");
        }
        Console.WriteLine("SYNTHETIC_PLATFORM_ESTIMATE_DECLINE_CANCEL_AND_CONSENT=PASS");
        await using (var db = factory.CreateDbContext())
        {
            var audit = await db.Set<PlatformOperationAuditRecord>().AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.SessionId == first.Id && x.Operation == PlatformOperationAuditCodes.GarageSelected).ToArrayAsync();
            var actors = await db.Set<GarageActorRecord>().AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.PlatformAssignmentId == assignmentId).ToArrayAsync();
            Program.Check(audit.Length == 3 && audit.Count(x => x.TenantId == fixtures.North.Id) == 2 &&
                audit.Count(x => x.TenantId == fixtures.South.Id) == 1 && actors.Length == 2 &&
                audit.All(x => actors.Any(a => a.Id == x.ActorId && a.TenantId == x.TenantId && a.EmployeeId == null)),
                "selection audit session and tenant actor attribution");
            var writes = await db.Set<PlatformOperationAuditRecord>().AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.SessionId == first.Id && x.TargetId == created.Result!.Id &&
                    (x.Operation == PlatformOperationAuditCodes.ServiceRequestCreated || x.Operation == PlatformOperationAuditCodes.ServiceRequestCreateReplayed)).ToArrayAsync();
            Program.Check(writes.Length == 2 && writes.All(x => x.TenantId == fixtures.North.Id && x.ActorId == created.Result!.CreatedById) &&
                writes.Count(x => x.Operation == PlatformOperationAuditCodes.ServiceRequestCreated) == 1 &&
                writes.Count(x => x.Operation == PlatformOperationAuditCodes.ServiceRequestCreateReplayed) == 1,
                "platform create and replay audit attribution");
        }
        Program.Stage("platform estimate serializes assignment lock and garage switch");
        var estimateRaceSource = await CreateRequest(browser, request with { Details = request.Details with { ReportedConcerns = "Synthetic estimate race" } },
            "synthetic-estimate-race-setup", cookie);
        Program.Check(estimateRaceSource.Status == HttpStatusCode.OK && estimateRaceSource.Result is not null, "estimate race request setup");
        var estimateRaceReady = await CheckInRequest(browser, estimateRaceSource.Result!.Id, estimateRaceSource.Result.Version, cookie);
        Program.Check(estimateRaceReady.Status == HttpStatusCode.OK && estimateRaceReady.Result is not null, "estimate race check-in setup");
        var estimateRaceOrder = await ConvertRequest(browser, estimateRaceReady.Result!.Id, estimateRaceReady.Result.Version, "synthetic-estimate-race-order", cookie);
        Program.Check(estimateRaceOrder.Status == HttpStatusCode.OK && estimateRaceOrder.Result is not null, "estimate race order setup");
        writeFault.PauseAudit();
        var estimateEntered = writeFault.AuditEntered!;
        var pendingEstimate = EstimateRequest(browser, new EstimateCommand("create", estimateRaceOrder.Result!.Id, null, draft,
            Key: "synthetic-estimate-race-key"), cookie);
        Task<HttpStatusCode>? estimateSwitch = null;
        try
        {
            await estimateEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            estimateSwitch = Status(browser, HttpMethod.Post, $"/fixture/select/{fixtures.South.Id}", cookie);
            Program.Check(!estimateSwitch.IsCompleted, "garage switch waits for estimate");
            var blocked = false;
            await using (var competitor = factory.CreateDbContext())
            {
                await competitor.Database.OpenConnectionAsync();
                await competitor.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT 500");
                try { await competitor.Database.ExecuteSqlInterpolatedAsync($"SELECT [Id] FROM [PlatformAccessAssignments] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {assignmentId}"); }
                catch (SqlException ex) when (ex.Number == 1222) { blocked = true; }
                finally { await competitor.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT -1"); }
            }
            Program.Check(blocked, "assignment update lock waits for estimate");
        }
        finally { writeFault.ResumeAudit(); }
        Program.Check((await pendingEstimate).Status == HttpStatusCode.OK && estimateSwitch is not null &&
            await estimateSwitch == HttpStatusCode.NoContent, "estimate commits before switch");
        Program.Check(await Status(browser, HttpMethod.Post, $"/fixture/select/{fixtures.North.Id}", cookie) == HttpStatusCode.NoContent,
            "north selected for repair race");
        Program.Stage("platform repair conversion serializes assignment lock and garage switch");
        var raceSetup = await CreateRequest(browser, request with { Details = request.Details with { ReportedConcerns = "Synthetic repair race" } },
            "synthetic-repair-race-setup", cookie);
        Program.Check(raceSetup.Status == HttpStatusCode.OK && raceSetup.Result is not null, "repair race setup");
        var raceReadyResult = await CheckInRequest(browser, raceSetup.Result!.Id, raceSetup.Result.Version, cookie);
        Program.Check(raceReadyResult.Status == HttpStatusCode.OK && raceReadyResult.Result is not null, "repair race platform check-in");
        var raceReady = raceReadyResult.Result!;
        writeFault.PauseAudit();
        var repairEntered = writeFault.AuditEntered!;
        var pendingRepair = ConvertRequest(browser, raceReady.Id, raceReady.Version, "synthetic-repair-race-key", cookie);
        Task<HttpStatusCode>? repairSwitch = null;
        try
        {
            await repairEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            repairSwitch = Status(browser, HttpMethod.Post, $"/fixture/select/{fixtures.South.Id}", cookie);
            Program.Check(!repairSwitch.IsCompleted, "garage switch waits for repair conversion");
            var blocked = false;
            await using (var competitor = factory.CreateDbContext())
            {
                await competitor.Database.OpenConnectionAsync();
                await competitor.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT 500");
                try { await competitor.Database.ExecuteSqlInterpolatedAsync($"SELECT [Id] FROM [PlatformAccessAssignments] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {assignmentId}"); }
                catch (SqlException ex) when (ex.Number == 1222) { blocked = true; }
                finally { await competitor.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT -1"); }
            }
            Program.Check(blocked, "assignment update lock waits for repair conversion");
        }
        finally { writeFault.ResumeAudit(); }
        Program.Check((await pendingRepair).Status == HttpStatusCode.OK && repairSwitch is not null &&
            await repairSwitch == HttpStatusCode.NoContent, "repair conversion commits before switch");
        Program.Check(await Status(browser, HttpMethod.Post, $"/fixture/select/{fixtures.North.Id}", cookie) == HttpStatusCode.NoContent,
            "north selected for subsequent service request race");
        Program.Stage("platform write serializes assignment lock and garage switch");
        writeFault.PauseAudit();
        var entered = writeFault.AuditEntered!;
        var pendingWrite = CreateExpectedRequest(browser, request, "synthetic-lock-test-key", cookie, fixtures.North.Id);
        Task<HttpStatusCode>? pendingSwitch = null;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            pendingSwitch = Status(browser, HttpMethod.Post, $"/fixture/select/{fixtures.South.Id}", cookie);
            Program.Check(!pendingSwitch.IsCompleted, "garage switch waits for the write");
            var blocked = false;
            await using (var competitor = factory.CreateDbContext())
            {
                await competitor.Database.OpenConnectionAsync();
                await competitor.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT 500");
                try
                {
                    await competitor.Database.ExecuteSqlInterpolatedAsync($"SELECT [Id] FROM [PlatformAccessAssignments] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {assignmentId}");
                }
                catch (SqlException ex) when (ex.Number == 1222) { blocked = true; }
                finally { await competitor.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT -1"); }
            }
            Program.Check(blocked, "assignment update lock waits for the write");
        }
        finally { writeFault.ResumeAudit(); }
        Program.Check((await pendingWrite).Status == HttpStatusCode.OK && pendingSwitch is not null &&
            await pendingSwitch == HttpStatusCode.NoContent, "write commits before switch");
        Program.Check((await CreateExpectedRequest(browser, request, "synthetic-stale-tab-key", cookie, fixtures.North.Id)).Status == HttpStatusCode.Forbidden,
            "stale tab cannot write to newly selected garage");
        await using (var verifyStale = factory.CreateDbContext())
            Program.Check(!await verifyStale.Set<CreateReplay>().IgnoreQueryFilters().AnyAsync(x => x.Key == "synthetic-stale-tab-key"),
                "stale request creates no replay");
        var southRequest = request with { CustomerId = fixtures.SouthCustomer.Id, VehicleId = southVehicle.Id };
        writeFault.Arm("PlatformOperationAuditEvents");
        try
        {
            Program.Check((await CreateExpectedRequest(browser, southRequest, "synthetic-bound-rollback-key", cookie, fixtures.South.Id)).Status == HttpStatusCode.Forbidden && writeFault.Injected,
                "expected garage audit failure denies write");
        }
        finally { writeFault.Disarm(); }
        await using (var verifyRollback = factory.CreateDbContext())
            Program.Check(!await verifyRollback.Set<CreateReplay>().IgnoreQueryFilters().AnyAsync(x => x.Key == "synthetic-bound-rollback-key"),
                "expected garage write rolls back replay on audit failure");
        var southCreated = await CreateRequest(browser, southRequest, key, cookie);
        Program.Check(southCreated.Status == HttpStatusCode.OK && southCreated.Result is not null &&
            southCreated.Result.Id != created.Result!.Id && southCreated.Result.CreatedById != created.Result.CreatedById,
            "same replay key is isolated by garage and actor");
        Program.Check((await ConvertRequest(browser, checkedIn.Id, checkedIn.Version, "synthetic-cross-conversion", cookie)).Status == HttpStatusCode.NotFound,
            "cross-garage repair conversion denied");
        Program.Check((await CheckInRequest(browser, checkedIn.Id, checkedIn.Version, cookie)).Status == HttpStatusCode.NotFound,
            "cross-garage check-in denied");
        Program.Check((await EstimateRequest(browser, new EstimateCommand("create", converted.Result!.Id, null, draft,
            Key: "synthetic-cross-estimate-key"), cookie)).Status == HttpStatusCode.NotFound, "cross-garage estimate denied");
        Program.Check((await ClaimRequest(browser, new ClaimCommand("review", claim.Result!.Id, claim.Result.Version), cookie)).Status == HttpStatusCode.NotFound,
            "cross-garage claim denied");
        Program.Check((await WorkRequest(browser, new WorkCommand("create", converted.Result!.Id, null,
            "synthetic-cross-garage-work-key"), cookie)).Status == HttpStatusCode.NotFound, "cross-garage work denied");
        Program.Check((await StockRequest(browser, new StockCommand("receipt", PartId: part.Result!.Part!.Id,
            LocationId: part.Result.Location!.Id, Quantity: 1, Reference: "SYNTHETIC", Key: "synthetic-cross-stock-receipt"), cookie)).Status == HttpStatusCode.NotFound,
            "cross-garage stock denied");
        Program.Check((await BillingRequest(browser, new BillingCommand("draft", invoice.Result!.Id, invoice.Result.Version,
            "synthetic-cross-billing-key"), cookie)).Status == HttpStatusCode.NotFound, "cross-garage billing denied");
        Program.Check((await DeliveryRequest(browser, new DeliveryCommand("cancel", prepared.Result!.Id, prepared.Result.Version,
            "synthetic-cross-delivery-key", Reason: "Synthetic"), cookie)).Status == HttpStatusCode.NotFound, "cross-garage delivery denied");
        foreach (var area in new[] { "orders", "estimates", "claims", "stock", "work", "billing", "delivery" })
        {
            var list = await ReadWorkspace(browser, area, 1, 10, cookie);
            Program.Check(list.Status == HttpStatusCode.OK && list.Count == 0, "south scoped workspace list " + area);
        }
        foreach (var area in new[] { "parts", "reservations", "adjustments", "stock-history" })
            Program.Check((await ReadWorkspace(browser, area, 1, 10, cookie)).Count == 0, "south scoped lookup " + area);
        foreach (var area in new[] { "stock-orders", "claim-orders", "billing-orders", "delivery-sources" })
            Program.Check((await ReadWorkspace(browser, area, 1, 10, cookie)).Count == 0, "south scoped eligible lookup " + area);
        foreach (var detail in detailTargets)
            Program.Check(await Status(browser, HttpMethod.Get, $"/fixture/detail/{detail.Area}/{detail.Id}", cookie) == HttpStatusCode.NotFound,
                "cross-garage detail denied " + detail.Area);
        Program.Check(await Status(browser, HttpMethod.Get, $"/fixture/detail/claim-approved/{claim.Result!.Id}", cookie) == HttpStatusCode.NotFound,
            "cross garage claim approved revision denied");
        Program.Check((await ReadPage<AutoCare360.Application.ServiceHistory.ServiceHistoryPage>(browser,
            $"/fixture/history/{request.VehicleId}", cookie)).Status == HttpStatusCode.NotFound, "cross-garage service history denied");
        var assignment = (await assignments.FindAsync(syntheticIdentity, PlatformPermission.SuperAdministrator, default)).Single();
        Program.Check(await assignments.RevokeAsync(assignmentId, assignment.Revision!, Guid.NewGuid(), TimeProvider.System, default),
            "synthetic super assignment revoked");
        Program.Check(await Status(browser, HttpMethod.Get, "/fixture/selected", cookie) == HttpStatusCode.NotFound,
            "revocation invalidates selected garage");
        Program.Check((await ReadCustomers(browser, 1, 10, cookie)).Status == HttpStatusCode.Forbidden,
            "revoked assignment cannot read customers");
        Program.Check((await ReadPage<VehiclePage>(browser, "/fixture/vehicles?page=1&size=10", cookie)).Status == HttpStatusCode.Forbidden &&
            (await ReadPage<ServiceRequestPage>(browser, "/fixture/requests?page=1&size=10", cookie)).Status == HttpStatusCode.Forbidden,
            "revoked assignment cannot read vehicles or requests");
        Program.Check(await Status(browser, HttpMethod.Post, $"/fixture/select/{fixtures.North.Id}", cookie) == HttpStatusCode.Forbidden,
            "revoked assignment cannot select");
        Program.Check((await CreateRequest(browser, request, "synthetic-after-revocation", cookie)).Status == HttpStatusCode.Forbidden,
            "revoked assignment cannot create");
        Program.Check((await ConvertRequest(browser, checkedIn.Id, checkedIn.Version, conversionKey, cookie)).Status == HttpStatusCode.Forbidden,
            "revoked assignment cannot replay conversion");
        Program.Check((await CheckInRequest(browser, southCreated.Result!.Id, southCreated.Result.Version, cookie)).Status == HttpStatusCode.Forbidden,
            "revoked assignment cannot check in");
        Program.Check((await EstimateRequest(browser, estimateCommand, cookie)).Status == HttpStatusCode.Forbidden,
            "revoked assignment cannot replay estimate");
        Program.Check((await ClaimRequest(browser, claimCreate, cookie)).Status == HttpStatusCode.Forbidden,
            "revoked assignment cannot replay claim");
        Program.Check((await WorkRequest(browser, workCreate, cookie)).Status == HttpStatusCode.Forbidden,
            "revoked assignment cannot replay work");
        Program.Check((await StockRequest(browser, partCommand, cookie)).Status == HttpStatusCode.Forbidden,
            "revoked assignment cannot replay stock");
        Program.Check((await BillingRequest(browser, invoiceCreate, cookie)).Status == HttpStatusCode.Forbidden,
            "revoked assignment cannot replay billing");
        Program.Check((await DeliveryRequest(browser, deliveryPrepare, cookie)).Status == HttpStatusCode.Forbidden,
            "revoked assignment cannot replay delivery");
        Console.WriteLine("SYNTHETIC_PLATFORM_ESTIMATE_ACTIONS_AND_REPLAY=PASS");
        Console.WriteLine("SYNTHETIC_PLATFORM_CHECK_IN_AND_ROLLBACK=PASS");
        Console.WriteLine("SYNTHETIC_PLATFORM_REPAIR_CONVERSION_AND_REPLAY=PASS");
        Console.WriteLine("SYNTHETIC_PLATFORM_SERVICE_REQUEST_REPLAY_ISOLATION_AND_ROLLBACK=PASS");
        if (new SqlConnectionStringBuilder(connection).InitialCatalog == KeycloakRequestTarget.Catalog)
            Console.WriteLine("KEYCLOAK_REQUEST_WRITE_GUARD=PASS");
        Console.WriteLine("SYNTHETIC_OIDC_GARAGE_SELECTION_AUDIT_REVOCATION=PASS");
        Program.Check(await sessions.RevokeAsync(first.Id, Convert.ToBase64String(first.RowVersion), Guid.NewGuid(), TimeProvider.System, default), "bound session revoked");
        Program.Check(await Status(browser, HttpMethod.Get, "/api/v1/auth/platform/session", cookie) == HttpStatusCode.Unauthorized, "revoked SQL state denies cookie");

        Program.Stage("bound SQL ticket logout and replay");
        var second = await SignIn(browser, provider);
        Program.Check(second.StatusCode == HttpStatusCode.Redirect, "second OIDC sign-in");
        var secondCookie = second.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith(PlatformAuthentication.CookieName + "=", StringComparison.Ordinal)).Split(';')[0];
        Program.Check(await Status(browser, HttpMethod.Post, "/fixture/logout", secondCookie) == HttpStatusCode.NoContent, "bound logout");
        Program.Check(await Status(browser, HttpMethod.Get, "/api/v1/auth/platform/session", secondCookie) == HttpStatusCode.Unauthorized, "logout cookie replay denied");
        await using (var db = factory.CreateDbContext())
        {
            var rows = await db.Set<PlatformSessionRecord>().AsNoTracking().Where(x => x.Issuer == Issuer && x.SubjectId == Subject).ToArrayAsync();
            var ids = rows.Select(r => r.Id).ToArray();
            Program.Check(rows.Length == 2 && rows.All(x => x.RevokedAt is not null) &&
                await db.Set<PlatformAuditRecord>().CountAsync(x => x.SessionId != null && ids.Contains(x.SessionId.Value) &&
                    (x.Action == (int)PlatformAuditAction.SessionCreated || x.Action == (int)PlatformAuditAction.SessionRevoked)) == 4,
                "bound session audit retained");
        }
    }

    private static async Task<HttpResponseMessage> SignIn(HttpClient client, SyntheticProvider provider)
    {
        var start = await client.GetAsync("/api/v1/auth/platform/sign-in");
        Program.Check(start.StatusCode == HttpStatusCode.Redirect, "OIDC redirect");
        var query = QueryHelpers.ParseQuery(start.Headers.Location!.Query);
        provider.Nonce = query["nonce"].ToString(); provider.Challenge = query["code_challenge"].ToString();
        Program.Check(query["code_challenge_method"] == "S256", "OIDC PKCE method");
        using var callback = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/platform/callback?code=synthetic-code&state=" + Uri.EscapeDataString(query["state"].ToString()));
        callback.Headers.Add("Cookie", string.Join("; ", start.Headers.GetValues("Set-Cookie").Select(x => x.Split(';')[0])));
        return await client.SendAsync(callback);
    }

    private static async Task<HttpStatusCode> Status(HttpClient client, HttpMethod method, string path, string cookie)
    {
        using var request = new HttpRequestMessage(method, path);
        if (!string.IsNullOrEmpty(cookie)) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    private static async Task<Guid?> Selected(HttpClient client, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/fixture/selected");
        request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<Guid>() : null;
    }

    private static async Task<(HttpStatusCode Status, ServiceRequestDto? Result)> CreateRequest(HttpClient client, CreateServiceRequest body, string key, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/fixture/service-requests") { Content = JsonContent.Create(body) };
        if (!string.IsNullOrEmpty(cookie)) request.Headers.Add("Cookie", cookie);
        request.Headers.Add("Idempotency-Key", key);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<ServiceRequestDto>() : null);
    }

    private static async Task<(HttpStatusCode Status, ServiceRequestDto? Result)> CreateExpectedRequest(HttpClient client, CreateServiceRequest body, string key, string cookie, Guid expected)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/platform/workspace/test-request") { Content = JsonContent.Create(body) };
        request.Headers.Add("Cookie", cookie);
        request.Headers.Add("Idempotency-Key", key);
        request.Headers.Add("X-Platform-Garage", expected.ToString("D"));
        using var response = await client.SendAsync(request);
        return (response.StatusCode, response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<ServiceRequestDto>() : null);
    }

    private sealed record ConvertFixture(Guid Id, string Version);
    private sealed record CustomerWriteFixture(string Action, Guid Id, string First, string Last, string Email, string Phone);
    private sealed record VehicleWriteFixture(string Action, Guid Id, Guid CustomerId, VehicleDetails Details);
    private static async Task<(HttpStatusCode Status, CustomerDto? Result)> CustomerWrite(HttpClient client, CustomerWriteFixture body, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/fixture/customer-write") { Content = JsonContent.Create(body) };
        if (!string.IsNullOrEmpty(cookie)) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, response.IsSuccessStatusCode && body.Action != "delete" ? await response.Content.ReadFromJsonAsync<CustomerDto>() : null);
    }
    private static async Task<(HttpStatusCode Status, VehicleDto? Result)> VehicleWrite(HttpClient client, VehicleWriteFixture body, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/fixture/vehicle-write") { Content = JsonContent.Create(body) };
        if (!string.IsNullOrEmpty(cookie)) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, response.IsSuccessStatusCode && body.Action != "delete" ? await response.Content.ReadFromJsonAsync<VehicleDto>() : null);
    }
    private static async Task<(HttpStatusCode Status, CustomerPage? Result)> ReadCustomers(HttpClient client, int page, int size, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/fixture/customers?page={page}&size={size}");
        if (!string.IsNullOrEmpty(cookie)) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<CustomerPage>() : null);
    }
    private static async Task<(HttpStatusCode Status, T? Result)> ReadPage<T>(HttpClient client, string path, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (!string.IsNullOrEmpty(cookie)) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<T>() : default);
    }
    private static async Task<(HttpStatusCode Status, int? Count)> ReadWorkspace(HttpClient client, string area, int page, int size, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/fixture/workspace-list/{area}?page={page}&size={size}");
        if (!string.IsNullOrEmpty(cookie)) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        if (!response.IsSuccessStatusCode) return (response.StatusCode, null);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (response.StatusCode, json.ValueKind == JsonValueKind.Array ? json.GetArrayLength() : json.GetProperty("totalCount").GetInt32());
    }
    private sealed record RequestMutationFixture(string Action, Guid Id, string Version, IntakeDetails? Details, DateTime? LocalTime, string? Reason);
    private static async Task<(HttpStatusCode Status, ServiceRequestDto? Result)> MutateRequest(HttpClient client, RequestMutationFixture body, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/fixture/request-mutate") { Content = JsonContent.Create(body) };
        if (!string.IsNullOrEmpty(cookie)) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<ServiceRequestDto>() : null);
    }
    private sealed class SyntheticPricing : IEstimatePricingPolicies
    {
        public PricingPolicy Get(Guid tenant) => new("USD", 2, 0.08m, 0.2m, "synthetic");
    }
    private static async Task<(HttpStatusCode Status, RepairOrderDto? Result)> ConvertRequest(HttpClient client, Guid id, string version, string key, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/fixture/convert") { Content = JsonContent.Create(new ConvertFixture(id, version)) };
        if (!string.IsNullOrEmpty(cookie)) request.Headers.Add("Cookie", cookie);
        request.Headers.Add("Idempotency-Key", key);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<RepairOrderDto>() : null);
    }

    private static async Task<(HttpStatusCode Status, ServiceRequestDto? Result)> CheckInRequest(HttpClient client, Guid id, string version, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/fixture/check-in") { Content = JsonContent.Create(new ConvertFixture(id, version)) };
        if (!string.IsNullOrEmpty(cookie)) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<ServiceRequestDto>() : null);
    }

    private static async Task<(HttpStatusCode Status, EstimateDto? Result)> EstimateRequest(HttpClient client, EstimateCommand body, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/fixture/estimate") { Content = JsonContent.Create(body) };
        if (!string.IsNullOrEmpty(cookie)) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<EstimateDto>() : null);
    }

    private static async Task<(HttpStatusCode Status, ClaimDto? Result)> ClaimRequest(HttpClient client, ClaimCommand body, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/fixture/claim") { Content = JsonContent.Create(body) };
        if (!string.IsNullOrEmpty(cookie)) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<ClaimDto>() : null);
    }

    private static async Task<(HttpStatusCode Status, WorkDetail? Result)> WorkRequest(HttpClient client, WorkCommand body, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/fixture/work") { Content = JsonContent.Create(body) };
        if (!string.IsNullOrEmpty(cookie)) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<WorkDetail>() : null);
    }

    private static async Task<(HttpStatusCode Status, StockResult? Result)> StockRequest(HttpClient client, StockCommand body, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/fixture/stock") { Content = JsonContent.Create(body) };
        if (!string.IsNullOrEmpty(cookie)) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<StockResult>() : null);
    }

    private static async Task<(HttpStatusCode Status, InvoiceDto? Result)> BillingRequest(HttpClient client, BillingCommand body, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/fixture/billing") { Content = JsonContent.Create(body) };
        if (!string.IsNullOrEmpty(cookie)) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<InvoiceDto>() : null);
    }

    private static async Task<(HttpStatusCode Status, DeliveryDto? Result)> DeliveryRequest(HttpClient client, DeliveryCommand body, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/fixture/delivery") { Content = JsonContent.Create(body) };
        if (!string.IsNullOrEmpty(cookie)) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<DeliveryDto>() : null);
    }

    private sealed class SyntheticProvider : HttpMessageHandler
    {
        private readonly RSA rsa = RSA.Create(2048);
        internal RsaSecurityKey Key => new(rsa) { KeyId = "synthetic-ticket-key" };
        internal string Nonce { get; set; } = "";
        internal string Challenge { get; set; } = "";
        internal string Failure { get; set; } = "";
        internal bool ObservedCodeVerifier { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var form = QueryHelpers.ParseQuery("?" + await request.Content!.ReadAsStringAsync(ct));
            var verifier = form["code_verifier"].ToString();
            ObservedCodeVerifier = !string.IsNullOrWhiteSpace(verifier) && Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))) == Challenge;
            if (!ObservedCodeVerifier) return new HttpResponseMessage(HttpStatusCode.BadRequest);
            var now = DateTime.UtcNow;
            var claims = new[] { new Claim(JwtRegisteredClaimNames.Iat, EpochTime.GetIntDate(now).ToString(System.Globalization.CultureInfo.InvariantCulture), ClaimValueTypes.Integer64),
                new Claim("nonce", Failure == "nonce" ? "wrong" : Nonce), new Claim("sub", Subject) };
            var token = new JwtSecurityToken(Issuer, PlatformAuthentication.KeycloakClientId, claims, now.AddMinutes(-1), now.AddMinutes(5),
                new SigningCredentials(Key, SecurityAlgorithms.RsaSha256));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new
                { access_token = "synthetic-ticket-token", id_token = new JwtSecurityTokenHandler().WriteToken(token), token_type = "Bearer", expires_in = 300 }), Encoding.UTF8, "application/json") };
        }
        protected override void Dispose(bool disposing) { if (disposing) rsa.Dispose(); base.Dispose(disposing); }
    }
}
