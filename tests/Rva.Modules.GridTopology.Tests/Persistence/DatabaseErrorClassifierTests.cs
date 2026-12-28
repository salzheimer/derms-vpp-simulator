using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rva.Modules.GridTopology.Persistence;

namespace Rva.Modules.GridTopology.Tests.Persistence;

/// <summary>Plan section 4: which database rejections are validation gaps (E-35, A-23, D-20) rather than expected outcomes or transient faults.</summary>
public class DatabaseErrorClassifierTests
{
    private static Exception Rejected(string sqlState, string? constraint = null) =>
        new DbUpdateException("save failed", new PostgresException("rejected", "ERROR", "ERROR", sqlState, constraintName: constraint));

    [Theory]
    [InlineData(PostgresErrorCodes.CheckViolation, "ck_assets_power_within_kva")]
    [InlineData(PostgresErrorCodes.CheckViolation, null)]                     // a trigger's check_violation (check_asset_lifecycle)
    [InlineData(PostgresErrorCodes.ForeignKeyViolation, "fk_asset_components_hardware_profile")]
    [InlineData(PostgresErrorCodes.UniqueViolation, "some_other_key")]
    [InlineData(PostgresErrorCodes.RaiseException, null)]                     // append-only trigger
    public void A_constraint_or_trigger_rejection_the_domain_missed_is_a_validation_gap(string sqlState, string? constraint) =>
        Assert.Equal(sqlState, DatabaseErrorClassifier.IsValidationGap(Rejected(sqlState, constraint))?.SqlState);

    [Theory]
    [InlineData(PostgresErrorCodes.UniqueViolation, DatabaseErrorClassifier.AssetCodeUnique)]       // expected: a raced duplicate
    [InlineData(PostgresErrorCodes.CheckViolation, DatabaseErrorClassifier.GridStateEventNotFuture)]  // expected: Q2
    [InlineData(PostgresErrorCodes.AdminShutdown, null)]                                             // transient
    [InlineData(PostgresErrorCodes.QueryCanceled, null)]
    public void Expected_outcomes_and_other_faults_are_not(string sqlState, string? constraint) =>
        Assert.Null(DatabaseErrorClassifier.IsValidationGap(Rejected(sqlState, constraint)));

    [Fact]
    public void The_wrapper_names_a_validation_gap_and_keeps_the_rejection()
    {
        var thrown = Rejected(PostgresErrorCodes.CheckViolation, "ck_assets_power_within_kva");

        var gap = new DatabaseValidationGapException(DatabaseErrorClassifier.IsValidationGap(thrown)!, thrown);

        Assert.Contains("validation gap", gap.Message, StringComparison.Ordinal);
        Assert.Contains("ck_assets_power_within_kva", gap.Message, StringComparison.Ordinal);
        Assert.Same(thrown, gap.InnerException);
    }
}
