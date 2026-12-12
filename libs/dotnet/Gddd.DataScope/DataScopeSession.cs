using System.Data;
using System.Data.Common;
using System.Text;

namespace Gddd.DataScope;

/// <summary>
/// Đặt sáu biến phiên của lớp 2 (docs/06 mục 3.3, db/README.md mục "Gddd.DataScope phải đặt biến phiên
/// thế nào") trong giao dịch hiện hành, bằng <c>set_config(..., true)</c> (tương đương <c>SET LOCAL</c>):
/// hết giao dịch thì hết hiệu lực, an toàn với PgBouncer chế độ giao dịch.
/// <list type="bullet">
/// <item><see cref="DataScopeKind.None"/>: không đặt gì; chính sách hàng trả 0 dòng (đóng mặc định).</item>
/// <item><see cref="DataScopeKind.Public"/>: thêm <c>SET LOCAL ROLE gddd_public_read</c>, chỉ đọc hai view
/// công khai. Chỉ tài khoản svc_transaction, svc_land_parcel được SET ROLE này; service khác lỗi 42501.</item>
/// </list>
/// </summary>
public static class DataScopeSession
{
    /// <summary>Vai trò cơ sở dữ liệu của đường công khai (db/common/migrations/V002__roles.sql).</summary>
    public const string PublicReadRole = "gddd_public_read";

    /// <summary>Tên sáu biến phiên theo thứ tự đặt.</summary>
    public static IReadOnlyList<string> VariableNames { get; } =
    [
        "app.actor_kind", "app.actor_id", "app.roles", "app.admin_unit_codes", "app.city_wide", "app.can_view_case_content",
    ];

    private const string SetConfigSql =
        "SELECT set_config('app.actor_kind', @gddd_actor_kind, true), " +
        "set_config('app.actor_id', @gddd_actor_id, true), " +
        "set_config('app.roles', @gddd_roles, true), " +
        "set_config('app.admin_unit_codes', @gddd_admin_unit_codes, true), " +
        "set_config('app.city_wide', @gddd_city_wide, true), " +
        "set_config('app.can_view_case_content', @gddd_can_view_case_content, true)";

    /// <summary>
    /// Giá trị sáu biến cho một ngữ cảnh, theo thứ tự <see cref="VariableNames"/>; null với
    /// <see cref="DataScopeKind.None"/> (không đặt gì).
    /// </summary>
    public static IReadOnlyList<string>? Values(DataScopeContext scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var kind = scope.Kind switch
        {
            DataScopeKind.Officer => "officer",
            DataScopeKind.ServiceAccount => "system",
            DataScopeKind.Citizen => "citizen",
            DataScopeKind.Public => "public",
            _ => null,
        };
        if (kind is null)
        {
            return null;
        }

        return
        [
            kind,
            scope.ActorId?.ToString("D") ?? string.Empty,
            ArrayLiteral(scope.RoleCodes),
            ArrayLiteral(scope.IsCityWide ? [] : scope.AdminUnitCodes),
            scope.IsCityWide ? "on" : "off",
            scope.CanViewCaseContent ? "on" : "off",
        ];
    }

    /// <summary>Mảng văn bản theo cú pháp mảng PostgreSQL, mỗi phần tử trong nháy kép đã thoát.</summary>
    public static string ArrayLiteral(IEnumerable<string> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var builder = new StringBuilder("{");
        var first = true;
        foreach (var item in items)
        {
            if (!first)
            {
                builder.Append(',');
            }

            first = false;
            builder.Append('"')
                .Append(item.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal))
                .Append('"');
        }

        return builder.Append('}').ToString();
    }

    /// <summary>Đặt biến phiên trên <paramref name="connection"/> trong giao dịch <paramref name="transaction"/>.</summary>
    public static void Apply(DbConnection connection, DbTransaction transaction, DataScopeContext scope)
    {
        using var command = CreateCommand(connection, transaction, scope);
        command?.ExecuteNonQuery();
    }

    /// <inheritdoc cref="Apply"/>
    public static async Task ApplyAsync(DbConnection connection, DbTransaction transaction, DataScopeContext scope, CancellationToken cancellationToken)
    {
        var command = CreateCommand(connection, transaction, scope);
        if (command is null)
        {
            return;
        }

        await using (command.ConfigureAwait(false))
        {
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static DbCommand? CreateCommand(DbConnection connection, DbTransaction transaction, DataScopeContext scope)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        var values = Values(scope);
        if (values is null)
        {
            return null;
        }

        var command = connection.CreateCommand();
        command.Transaction = transaction;
        // Câu lệnh cố định; mọi giá trị đi bằng tham số. Tên vai trò công khai là hằng.
#pragma warning disable CA2100
        command.CommandText = scope.Kind == DataScopeKind.Public
            ? "SET LOCAL ROLE " + PublicReadRole + "; " + SetConfigSql
            : SetConfigSql;
#pragma warning restore CA2100
        string[] names = ["gddd_actor_kind", "gddd_actor_id", "gddd_roles", "gddd_admin_unit_codes", "gddd_city_wide", "gddd_can_view_case_content"];
        for (var i = 0; i < names.Length; i++)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = names[i];
            parameter.DbType = DbType.String;
            parameter.Value = values[i];
            command.Parameters.Add(parameter);
        }

        return command;
    }
}
