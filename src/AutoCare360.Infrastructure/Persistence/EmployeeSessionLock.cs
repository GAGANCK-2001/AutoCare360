using System.Data;
using AutoCare360.Domain.Users;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence;

internal static class EmployeeSessionLock
{
    internal static Task<EmployeeSession?> ReadAsync(AutoCare360DbContext db, string id, CancellationToken ct)
    {
        var key = new SqlParameter("@id", SqlDbType.VarChar, 64) { Value = id };
        return db.Set<EmployeeSession>()
            .FromSqlRaw("SELECT * FROM [EmployeeSessions] WITH (UPDLOCK) WHERE [Id] = @id", key)
            .SingleOrDefaultAsync(ct);
    }
}
