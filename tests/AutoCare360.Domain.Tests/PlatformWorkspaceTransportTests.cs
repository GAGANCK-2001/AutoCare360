using System.Reflection;
using System.Security.Claims;
using AutoCare360.Api.Controllers;
using AutoCare360.Api.Security;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class PlatformWorkspaceTransportTests
{
    [Fact]
    public async Task WorkspaceIsProtectedByTheDenyAllPlatformPolicy()
    {
        var attribute = typeof(PlatformWorkspaceController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.Equal("platform.garages.read", attribute?.Policy);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(OperationalAuthorization.AddPolicies);
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<AuthorizationOptions>>().Value;
        var policy = options.GetPolicy(attribute!.Policy!);
        Assert.NotNull(policy);
        Assert.Contains(policy!.Requirements, requirement => requirement is Microsoft.AspNetCore.Authorization.Infrastructure.AssertionRequirement);
        var forged = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("platform-provider-issuer", "https://localhost:8443/realms/autocare360"),
             new Claim("sub", "synthetic-subject"), new Claim("platform_admin", "true")], "EmployeeSession"));
        var result = await provider.GetRequiredService<IAuthorizationService>()
            .AuthorizeAsync(forged, new Microsoft.AspNetCore.Http.DefaultHttpContext(), attribute.Policy!);
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task UnauthenticatedRequestsFailBeforeWorkspaceServicesAreResolved()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllers();
        using var provider = services.BuildServiceProvider();
        var controller = new PlatformWorkspaceController(provider, null!)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = provider } }
        };
        var result = Assert.IsType<ObjectResult>(await controller.SelectGarage(Guid.NewGuid(), default));
        Assert.Equal(400, result.StatusCode);
        var deleteCustomer = Assert.IsType<ObjectResult>(await controller.DeleteCustomer(Guid.NewGuid(), default));
        Assert.Equal(400, deleteCustomer.StatusCode);
        var deleteVehicle = Assert.IsType<ObjectResult>(await controller.DeleteVehicle(Guid.NewGuid(), default));
        Assert.Equal(400, deleteVehicle.StatusCode);
        var create = Assert.IsType<ObjectResult>(await controller.CreateRequest(null!, "synthetic-key", default));
        Assert.Equal(400, create.StatusCode);
        var checkIn = Assert.IsType<ObjectResult>(await controller.CheckIn(Guid.NewGuid(), new CheckInRequestBody("synthetic"), default));
        Assert.Equal(400, checkIn.StatusCode);
        var convert = Assert.IsType<ObjectResult>(await controller.ConvertToRepairOrder(Guid.NewGuid(), new ConvertRequestBody("synthetic"), "synthetic-key", default));
        Assert.Equal(400, convert.StatusCode);
        var schedule = Assert.IsType<ObjectResult>(await controller.ScheduleRequest(Guid.NewGuid(), new ScheduleRequestBody("synthetic", DateTime.UtcNow), default));
        Assert.Equal(400, schedule.StatusCode);
        var cancel = Assert.IsType<ObjectResult>(await controller.CancelRequest(Guid.NewGuid(), new CancelRequestBody("synthetic", null), default));
        Assert.Equal(400, cancel.StatusCode);
        var estimate = Assert.IsType<ObjectResult>(await controller.CreateEstimate(Guid.NewGuid(), new AutoCare360.Application.Estimates.EstimateDraft([]), "synthetic-key", default));
        Assert.Equal(400, estimate.StatusCode);
        var revise = Assert.IsType<ObjectResult>(await controller.ReviseEstimate(Guid.NewGuid(), new EstimateChangeBody("synthetic", null), "synthetic-key", default));
        Assert.Equal(400, revise.StatusCode);
        var review = Assert.IsType<ObjectResult>(await controller.ReviewClaim(Guid.NewGuid(), new ClaimVersionBody("synthetic", null), default));
        Assert.Equal(400, review.StatusCode);
        var stock = Assert.IsType<ObjectResult>(await controller.ApproveStockAdjustment(Guid.NewGuid(), new StockVersionBody(Guid.NewGuid(), "synthetic"), "synthetic-key", default));
        Assert.Equal(400, stock.StatusCode);
        var work = Assert.IsType<ObjectResult>(await controller.CreateWork(Guid.NewGuid(), "synthetic-key", default));
        Assert.Equal(400, work.StatusCode);
        Assert.IsType<NotFoundResult>(await controller.UpdateWork(Guid.NewGuid(), "unrecognized", null!, "synthetic-key", default));
        var billing = Assert.IsType<ObjectResult>(await controller.ReversePayment(Guid.NewGuid(), new ReversalBody("synthetic", Guid.NewGuid(), "synthetic"), "synthetic-key", default));
        Assert.Equal(400, billing.StatusCode);
        var delivery = Assert.IsType<ObjectResult>(await controller.CancelDelivery(Guid.NewGuid(), new CancelDeliveryBody("synthetic", "synthetic"), "synthetic-key", default));
        Assert.Equal(400, delivery.StatusCode);
        var selected = Assert.IsType<ObjectResult>(await controller.SelectedGarage(default));
        Assert.Equal(503, selected.StatusCode);
        var requests = Assert.IsType<ObjectResult>(await controller.ListRequests(new AutoCare360.Application.ServiceRequests.ServiceRequestQuery(1, 10), default));
        Assert.Equal(503, requests.StatusCode);
        var customers = Assert.IsType<ObjectResult>(await controller.ListCustomers(new AutoCare360.Application.Customers.CustomerListQuery(), default));
        Assert.Equal(503, customers.StatusCode);
        var vehicles = Assert.IsType<ObjectResult>(await controller.ListVehicles(new AutoCare360.Application.Vehicles.VehicleListQuery(), default));
        Assert.Equal(503, vehicles.StatusCode);
        foreach (var response in new[] { await controller.ListOrders(), await controller.ListEstimates(), await controller.ListClaims(),
            await controller.ListWork(), await controller.ListInventory(), await controller.ListInvoices(), await controller.ListDeliveries(),
            await controller.ListParts(), await controller.ListReservations(), await controller.ListAdjustments(),
            await controller.ListStockHistory(), await controller.ListTechnicians(), await controller.StockLocation(default),
            await controller.StockOrders(), await controller.ClaimOrders(), await controller.BillingOrders(), await controller.DeliverySources(),
            await controller.ReadHistory(Guid.NewGuid()) })
            Assert.Equal(503, Assert.IsType<ObjectResult>(response).StatusCode);
        var id = Guid.NewGuid();
        foreach (var response in new[] { await controller.GetCustomer(id, default), await controller.GetVehicle(id, default),
            await controller.GetRequest(id, default), await controller.GetOrder(id, default), await controller.GetEstimate(id, default),
            await controller.GetClaim(id, default), await controller.GetWork(id, default), await controller.GetInvoice(id, default),
            await controller.GetDelivery(id, default), await controller.ClaimApprovedRevision(id, default), await controller.InvoicePayments(id, default) })
            Assert.Equal(503, Assert.IsType<ObjectResult>(response).StatusCode);
    }

    [Fact]
    public void LocalCompositionSharesSessionGatesWithoutCapturingScopedDatabaseServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<LocalPlatformTicketStore>();
        services.AddSingleton<IEstimatePricingPolicies>(new AutoCare360.Infrastructure.Security.ConfigurationEstimatePricingPolicies(
            new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build()));
        services.AddDbContextFactory<AutoCare360DbContext>(options => options.UseSqlServer(
            "Server=localhost;Database=synthetic;Integrated Security=true;TrustServerCertificate=true"), ServiceLifetime.Scoped);
        services.AddLocalPlatformWorkspace();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        Assert.Same(first.ServiceProvider.GetRequiredService<PlatformGarageSelectionCoordinator>(),
            second.ServiceProvider.GetRequiredService<PlatformGarageSelectionCoordinator>());
        Assert.Same(first.ServiceProvider.GetRequiredService<DatabaseBoundPlatformTicketStore>(),
            second.ServiceProvider.GetRequiredService<DatabaseBoundPlatformTicketStore>());
        Assert.NotSame(first.ServiceProvider.GetRequiredService<PlatformServiceRequestCreator>(),
            second.ServiceProvider.GetRequiredService<PlatformServiceRequestCreator>());
    }

    [Fact]
    public void OptInReplacesOnlyThePlatformPolicyAndInstallsBoundTicketStore()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<LocalPlatformTicketStore>();
        services.AddDbContextFactory<AutoCare360DbContext>(options => options.UseSqlServer(
            "Server=localhost;Database=synthetic;Integrated Security=true;TrustServerCertificate=true"), ServiceLifetime.Scoped);
        services.AddAuthorization(OperationalAuthorization.AddPolicies);
        services.AddLocalPlatformWorkspace();
        services.EnableLocalPlatformWorkspace();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var options = provider.GetRequiredService<IOptions<AuthorizationOptions>>().Value;
        var platform = options.GetPolicy("platform.garages.read")!;
        Assert.Equal([PlatformAuthentication.CookieScheme], platform.AuthenticationSchemes);
        Assert.Contains(platform.Requirements, r => r is PlatformDirectoryAssignmentRequirement);
        Assert.NotNull(options.GetPolicy("customers.read"));
        var cookies = provider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(PlatformAuthentication.CookieScheme);
        Assert.Same(provider.GetRequiredService<DatabaseBoundPlatformTicketStore>(), cookies.SessionStore);
    }
}
