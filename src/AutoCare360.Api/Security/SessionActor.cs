using AutoCare360.Application.ServiceRequests;
using AutoCare360.Application.Users;
using AutoCare360.Application.Tenancy;

namespace AutoCare360.Api.Security;

internal sealed class SessionActor(IHttpContextAccessor accessor) : ICurrentActor
{
    public Guid EmployeeId => accessor.HttpContext?.Items[EmployeeTicketStore.CurrentEmployee] is CurrentEmployee employee
        && accessor.HttpContext.Items[EmployeeTicketStore.CurrentSession] is string
        ? employee.UserId : throw new TenantContextUnavailableException();
}
