using System.Text;
using Microsoft.Data.SqlClient;

// Never include exception messages, SQL text, parameters, connection strings, or fixture values.
internal static class HarnessDiagnostics
{
    internal static string Describe(string phase, Exception exception)
    {
        var output = new StringBuilder($"FAILED {phase}");
        for (var current = exception; current is not null; current = current.InnerException)
        {
            output.Append($"\n  {current.GetType().FullName}");
            if (current is SqlException sql)
                foreach (SqlError error in sql.Errors)
                    output.Append($" (SQL {error.Number}, class {error.Class}, state {error.State}, line {error.LineNumber})");
        }
        return output.ToString();
    }
}
