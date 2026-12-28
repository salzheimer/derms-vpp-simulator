using Npgsql;

namespace Rva.Modules.GridTopology.Persistence;

/// <summary>
/// The database rejected a change the domain accepted: a constraint or trigger the module's own rules should have
/// caught first (plan p1-s01, section 4). An unexpected failure, so a 500; the host logs it once at Error, with the
/// database's rejection as the inner exception. Its message names the SQLSTATE and constraint for the log only; no
/// response carries it.
/// </summary>
internal sealed class DatabaseValidationGapException(PostgresException rejection, Exception thrown)
    : Exception(
        $"The database rejected a GridTopology change the domain had accepted, a validation gap (SQLSTATE {rejection.SqlState}" +
        (rejection.ConstraintName is { } constraint ? $", constraint {constraint})." : ")."),
        thrown);
