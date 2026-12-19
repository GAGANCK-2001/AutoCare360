using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace AutoCare360.Api.Security;

internal sealed class RequestTicketStore : ITicketStore
{
    private static EmployeeTicketStore Resolve(HttpContext context) =>
        context.RequestServices.GetRequiredService<EmployeeTicketStore>();

    public Task<string> StoreAsync(AuthenticationTicket ticket, HttpContext context, CancellationToken ct) =>
        Resolve(context).StoreAsync(ticket, context, ct);
    public Task<AuthenticationTicket?> RetrieveAsync(string key, HttpContext context, CancellationToken ct) =>
        Resolve(context).RetrieveAsync(key, context, ct);
    public Task RemoveAsync(string key, HttpContext context, CancellationToken ct) =>
        Resolve(context).RemoveAsync(key, context, ct);
    public Task RenewAsync(string key, AuthenticationTicket ticket, HttpContext context, CancellationToken ct) =>
        Resolve(context).RenewAsync(key, ticket, context, ct);

    public Task<string> StoreAsync(AuthenticationTicket ticket) => throw new NotSupportedException();
    public Task<AuthenticationTicket?> RetrieveAsync(string key) => throw new NotSupportedException();
    public Task RemoveAsync(string key) => throw new NotSupportedException();
    public Task RenewAsync(string key, AuthenticationTicket ticket) => throw new NotSupportedException();
}
