using AutoCare360.Application.Claims;
using AutoCare360.Application.Inventory;
using AutoCare360.Application.Estimates;
using AutoCare360.Api.Errors;
using AutoCare360.Api.Security;
using AutoCare360.Application.Users;
using AutoCare360.Application.Tenancy;
using AutoCare360.Infrastructure.Security;
using Microsoft.AspNetCore.Routing.Constraints;
using AutoCare360.Application.Customers;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Application.RepairOrders;
using AutoCare360.Application.Vehicles;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

var provisionLocal = args is ["--provision-local"];
var builder = WebApplication.CreateBuilder(provisionLocal ? [] : args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();

var localRequested = builder.Configuration.GetValue("LocalDevelopment:Enabled", false);
var testingRequested = builder.Configuration.GetValue("AuthenticationTesting:Enabled", false);
if (localRequested && (!builder.Environment.IsDevelopment() || testingRequested))
    throw new InvalidOperationException("Local development mode requires Development and cannot be combined with authentication testing.");
var authRequested = localRequested || testingRequested;
var authEnabled = localRequested || testingRequested && (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Test"));
var platformLoginRequested = builder.Configuration.GetValue("PlatformIdentity:LocalSignInEnabled", false);
if (platformLoginRequested && !localRequested)
    throw new InvalidOperationException("Platform sign-in requires the guarded local development host.");
var platformWorkspaceRequested = builder.Configuration.GetValue("PlatformIdentity:LocalWorkspaceEnabled", false);
if (platformWorkspaceRequested && (!platformLoginRequested || builder.Configuration["PlatformIdentity:Provider"] != "Keycloak"))
    throw new InvalidOperationException("Platform workspace requires guarded local Keycloak sign-in.");
builder.Services.AddSingleton(new PlatformLocalMode(platformLoginRequested));
var operationalEnabled = localRequested || authEnabled && builder.Configuration.GetValue("AuthenticationTesting:EnableOperations", false);
var angularEnabled = localRequested || operationalEnabled && builder.Configuration.GetValue("AuthenticationTesting:ServeAngular", false);
if (localRequested) builder.Configuration["AuthenticationTesting:Port"] = PlatformAuthentication.LocalPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
var localDatabase = localRequested ? new LocalDevelopmentDatabase(builder.Configuration.GetConnectionString("AutoCare360")) : null;
var authDatabase = authEnabled && !localRequested
    ? new SqlAuthenticationDatabase(builder.Configuration.GetConnectionString("AuthenticationTesting"), operationalEnabled, angularEnabled,
        builder.Environment.IsEnvironment("Test") && builder.Configuration.GetValue("AuthenticationTesting:ServiceRequestValidation", false),
        builder.Environment.IsEnvironment("Test") && builder.Configuration.GetValue("AuthenticationTesting:TenantIsolationRerun", false))
    : null;
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentTenant, SessionTenant>();
builder.Services.AddScoped<IOperationalWriteBoundary, OperationalWriteBoundary>();
builder.Services.AddDbContextFactory<AutoCare360DbContext>(options =>
{
    options.UseSqlServer(localDatabase?.ConnectionString ?? authDatabase?.ConnectionString ?? builder.Configuration.GetConnectionString("AutoCare360"));
    if (authDatabase is not null) options.AddInterceptors(authDatabase);
    if (localDatabase is not null) options.AddInterceptors(localDatabase);
}, ServiceLifetime.Scoped);

builder.Services.AddScoped<ICustomerRepository, CustomerRepository>();
builder.Services.AddScoped<ICustomerService, CustomerService>();
builder.Services.AddScoped<IVehicleRepository, VehicleRepository>();
builder.Services.AddScoped<IVehicleService, VehicleService>();
builder.Services.AddScoped<IServiceRequestRepository, ServiceRequestRepository>();
builder.Services.AddScoped<ServiceRequestService>();
builder.Services.AddScoped<IRepairOrderRepository, RepairOrderRepository>();
builder.Services.AddScoped<RepairOrderService>();
builder.Services.AddScoped<IClaimRepository, ClaimRepository>();
builder.Services.AddScoped<ClaimService>();
builder.Services.AddScoped<AutoCare360.Application.Billing.IBillingRepository, BillingRepository>();
builder.Services.AddScoped<AutoCare360.Application.Billing.BillingService>();
builder.Services.AddScoped<AutoCare360.Application.ServiceHistory.IServiceHistoryReader, ServiceHistoryReader>();
builder.Services.AddScoped<AutoCare360.Application.ServiceHistory.ServiceHistoryService>();
builder.Services.AddScoped<AutoCare360.Application.Delivery.IDeliveryRepository, DeliveryRepository>();
builder.Services.AddScoped<AutoCare360.Application.Delivery.DeliveryService>();
builder.Services.AddScoped<IStockRepository, StockRepository>();
builder.Services.AddScoped<StockService>();
builder.Services.AddScoped<AutoCare360.Application.WorkExecution.IWorkRepository, WorkRepository>();
builder.Services.AddScoped<AutoCare360.Application.WorkExecution.WorkService>();
builder.Services.AddScoped<IEstimateRepository, EstimateRepository>();
builder.Services.AddScoped<EstimateService>();
builder.Services.AddSingleton<IEstimatePricingPolicies, ConfigurationEstimatePricingPolicies>();
builder.Services.AddScoped<ICurrentActor, SessionActor>();

builder.Services.AddScoped<IAccountStore, AccountStore>();
builder.Services.AddScoped<IGarageAdministrationReader, GarageAdministrationReader>();
builder.Services.AddScoped<IPlatformGarageDirectory, PlatformGarageDirectory>();
builder.Services.AddSingleton<IAccountPasswords, FrameworkAccountPasswords>();
builder.Services.AddSingleton<IChallengeSecrets, ChallengeSecrets>();
builder.Services.AddSingleton(TimeProvider.System);
if (authEnabled) builder.AddEmployeeAuthentication();
if (platformLoginRequested)
{
    builder.AddLocalPlatformSignIn();
    builder.Services.AddLocalPlatformWorkspace();
    if (platformWorkspaceRequested) builder.Services.EnableLocalPlatformWorkspace();
}

var app = builder.Build();

if (provisionLocal)
{
    await LocalAdministratorCommand.RunAsync(app);
    return;
}

// The opt-in SQL harness verifies the live API process before sending mutations.
if (app.Environment.IsEnvironment("Test") &&
    app.Configuration.GetValue<bool>("AuthenticationTesting:ServiceRequestValidation"))
{
    if (!operationalEnabled || authDatabase is null)
        throw new InvalidOperationException("Service request validation requires the guarded operational host.");
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<AutoCare360DbContext>();
    await db.Database.OpenConnectionAsync();
    await db.Database.CloseConnectionAsync();
}

app.UseExceptionHandler();
app.UseRouting();
app.UseWhen(
    context => context.Request.Path.StartsWithSegments("/api"),
    api => api.UseStatusCodePages(async status =>
    {
        await Results.Problem(statusCode: status.HttpContext.Response.StatusCode)
            .ExecuteAsync(status.HttpContext);
    }));

app.UseEmployeeAuthentication(authRequested, authEnabled, operationalEnabled, angularEnabled);

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseDefaultFiles();
app.UseStaticFiles();
if (!authEnabled) app.UseHttpsRedirection();
app.MapControllers();
var nonFileRoute = new NonFileNameRouteConstraint();
app.UseWhen(
    context => context.GetEndpoint() is null &&
        !context.Request.Path.StartsWithSegments("/api") &&
        (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)) &&
        nonFileRoute.Match(context, null, "path",
            new RouteValueDictionary { ["path"] = context.Request.Path.Value }, RouteDirection.IncomingRequest),
    spa =>
    {
        spa.Use(async (context, next) =>
        {
            var originalPath = context.Request.Path;
            context.Request.Path = "/index.html";
            try
            {
                await next(context);
            }
            finally
            {
                context.Request.Path = originalPath;
            }
        });
        spa.UseStaticFiles();
    });

app.Run();

public partial class Program;
