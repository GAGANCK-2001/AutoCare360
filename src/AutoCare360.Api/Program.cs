using AutoCare360.Api.Errors;
using AutoCare360.Application.Users;
using AutoCare360.Infrastructure.Security;
using Microsoft.AspNetCore.Routing.Constraints;
using AutoCare360.Application.Customers;
using AutoCare360.Application.Vehicles;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();

builder.Services.AddDbContextFactory<AutoCare360DbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("AutoCare360")));

builder.Services.AddScoped<ICustomerRepository, CustomerRepository>();
builder.Services.AddScoped<ICustomerService, CustomerService>();
builder.Services.AddScoped<IVehicleRepository, VehicleRepository>();
builder.Services.AddScoped<IVehicleService, VehicleService>();

builder.Services.AddScoped<IAccountStore, AccountStore>();
builder.Services.AddSingleton<IAccountPasswords, FrameworkAccountPasswords>();
builder.Services.AddSingleton<IChallengeSecrets, ChallengeSecrets>();
builder.Services.AddSingleton(TimeProvider.System);
// AccountManagement and provisioning require an approved local password blocklist
// before registration. This story exposes no account entry points.

var app = builder.Build();

app.UseExceptionHandler();
app.UseRouting();
app.UseWhen(
    context => context.Request.Path.StartsWithSegments("/api"),
    api => api.UseStatusCodePages(async status =>
    {
        await Results.Problem(statusCode: status.HttpContext.Response.StatusCode)
            .ExecuteAsync(status.HttpContext);
    }));

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseHttpsRedirection();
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
