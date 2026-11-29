using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace FixFlow.Api.Infrastructure.Data;

public static class DbErrors
{
    /// <summary>
    /// A unique index refused the row (SQL Server 2601/2627). Services check for duplicates first; this catches the
    /// race where two requests add the same name at the same moment.
    /// </summary>
    public static bool IsUniqueViolation(DbUpdateException e) => e.InnerException is SqlException { Number: 2601 or 2627 };

    /// <summary>A foreign key refused the row (SQL Server 547): the referenced row was deleted, or is still referenced.</summary>
    public static bool IsForeignKeyViolation(DbUpdateException e) => e.InnerException is SqlException { Number: 547 };
}
