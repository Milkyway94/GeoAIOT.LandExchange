namespace Gddd.Reporting.Domain;

// Giá trị enum lấy đúng từ db/reporting/migrations/V001__init.sql và db/common/migrations/V001__init.sql.
// Tên Postgres là snake_case của tên C# (Npgsql NpgsqlSnakeCaseNameTranslator); không thêm giá trị mới.

/// <summary>Enum <c>reporting.export_request_status</c>.</summary>
public enum ExportRequestStatus
{
    /// <summary>pending_approval</summary>
    PendingApproval,

    /// <summary>approved</summary>
    Approved,

    /// <summary>rejected</summary>
    Rejected,

    /// <summary>completed</summary>
    Completed,

    /// <summary>failed</summary>
    Failed,
}

/// <summary>Enum <c>reporting.report_frequency</c>.</summary>
public enum ReportFrequency
{
    /// <summary>monthly</summary>
    Monthly,

    /// <summary>quarterly</summary>
    Quarterly,

    /// <summary>semiannual</summary>
    Semiannual,

    /// <summary>annual</summary>
    Annual,
}

/// <summary>Enum <c>reporting.periodic_report_status</c>.</summary>
public enum PeriodicReportStatus
{
    /// <summary>not_started</summary>
    NotStarted,

    /// <summary>preparing</summary>
    Preparing,

    /// <summary>finalized</summary>
    Finalized,

    /// <summary>overdue</summary>
    Overdue,

    /// <summary>adjusted</summary>
    Adjusted,
}

/// <summary>Enum <c>reporting.data_quality_value_type</c>.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Giá trị enum phải khớp đúng enum Postgres (integer, decimal).")]
public enum DataQualityValueType
{
    /// <summary>integer</summary>
    Integer,

    /// <summary>decimal</summary>
    Decimal,

    /// <summary>percent</summary>
    Percent,
}

/// <summary>Enum <c>reporting.data_quality_severity</c>.</summary>
public enum DataQualitySeverity
{
    /// <summary>low</summary>
    Low,

    /// <summary>medium</summary>
    Medium,

    /// <summary>high</summary>
    High,
}

/// <summary>Enum <c>common.sync_error_code</c>.</summary>
public enum SyncErrorCode
{
    /// <summary>e_mismatch_owner</summary>
    EMismatchOwner,

    /// <summary>e_area_diff</summary>
    EAreaDiff,

    /// <summary>e_addr_unresolved</summary>
    EAddrUnresolved,

    /// <summary>e_treasury_ref</summary>
    ETreasuryRef,

    /// <summary>e_cert_not_found</summary>
    ECertNotFound,

    /// <summary>e_other</summary>
    EOther,
}

/// <summary>Chuyển enum sang chuỗi snake_case đúng như Postgres và hợp đồng API.</summary>
public static class EnumText
{
    /// <summary>Tên snake_case của một giá trị enum (PendingApproval → pending_approval).</summary>
    public static string Of<TEnum>(TEnum value)
        where TEnum : struct, Enum => ToSnake(value.ToString());

    /// <summary>Đọc giá trị enum từ chuỗi snake_case; null khi không khớp giá trị nào.</summary>
    public static TEnum? Parse<TEnum>(string? text)
        where TEnum : struct, Enum
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        foreach (var value in Enum.GetValues<TEnum>())
        {
            if (string.Equals(Of(value), text, StringComparison.Ordinal))
            {
                return value;
            }
        }

        return null;
    }

    /// <summary>PascalCase sang snake_case theo cùng quy tắc với NpgsqlSnakeCaseNameTranslator cho tên đơn giản.</summary>
    public static string ToSnake(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var builder = new System.Text.StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c))
            {
                if (i > 0)
                {
                    builder.Append('_');
                }

                builder.Append(char.ToLowerInvariant(c));
            }
            else
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }
}
