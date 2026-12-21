using System.Text;
using Gddd.Testing;

namespace Gddd.Reporting.Integration.Tests;

/// <summary>
/// Dựng bảng báo cáo trong ClickHouse đúng cột, kiểu của infra/etl/dbt/mart-columns.txt (hợp đồng giữa dbt và
/// reporting-service; kiem-thu.sh của ETL so bảng dbt sinh ra với cùng tệp) rồi nạp DỮ LIỆU GIẢ LẬP. Mọi mã, số tiền dưới
/// đây là giả lập để kiểm thử, không phải số liệu nghiệp vụ.
/// </summary>
public sealed class ClickHouseSeed(Uri endpoint, string user, string password) : IDisposable
{
    public const string Case1 = "00000000-0000-4000-8000-0000000c0001";
    public const string Case2 = "00000000-0000-4000-8000-0000000c0002";
    public const string Case3 = "00000000-0000-4000-8000-0000000c0003";
    public const string Case4 = "00000000-0000-4000-8000-0000000c0004";
    public const string Case5 = "00000000-0000-4000-8000-0000000c0005";

    private readonly HttpClient _http = new() { BaseAddress = endpoint };

    public static string MartColumnsPath => Path.Combine(RepoPaths.Root, "infra", "etl", "dbt", "mart-columns.txt");

    public async Task ExecuteAsync(string sql)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/?database=reporting") { Content = new StringContent(sql, Encoding.UTF8) };
        request.Headers.Add("X-ClickHouse-User", user);
        request.Headers.Add("X-ClickHouse-Key", password);
        using var response = await _http.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException("ClickHouse lỗi: " + body + "\n" + sql);
        }
    }

    public async Task CreateMartsAsync()
    {
        using (var request = new HttpRequestMessage(HttpMethod.Post, "/") { Content = new StringContent("CREATE DATABASE IF NOT EXISTS reporting") })
        {
            request.Headers.Add("X-ClickHouse-User", user);
            request.Headers.Add("X-ClickHouse-Key", password);
            using var response = await _http.SendAsync(request);
            response.EnsureSuccessStatusCode();
        }

        var tables = File.ReadAllLines(MartColumnsPath)
            .Where(l => l.Length > 0)
            .Select(l => l.Split('\t'))
            .GroupBy(p => p[0]);
        foreach (var table in tables)
        {
            var columns = string.Join(", ", table.Select(p => $"`{p[1]}` {p[2]}"));
            await ExecuteAsync($"CREATE TABLE {table.Key} ({columns}) ENGINE = MergeTree ORDER BY tuple()");
        }
    }

    public async Task SeedAsync()
    {
        const string b = "'00000000-0000-4000-8000-0000000b0001'";
        await ExecuteAsync($"""
            INSERT INTO dim_admin_unit VALUES
            ('GL000', 'Thành phố Giả lập', 'city', NULL, 'active', NULL, NULL, 1, now64(6)),
            ('GL001', 'Phường Giả lập A', 'ward', 'GL000', 'active', 'GL-CU-1', {b}, 1, now64(6)),
            ('GL002', 'Xã Giả lập B', 'commune', 'GL000', 'active', 'GL-CU-2', {b}, 1, now64(6)),
            ('GL099', 'Phường Giả lập Cũ', 'ward', 'GL000', 'merged', 'GL-CU-1', NULL, 0, now64(6))
            """);
        await ExecuteAsync("INSERT INTO dim_land_type VALUES ('ODT', 'Đất ở tại đô thị (giả lập)', now64(6))");
        await ExecuteAsync($"""
            INSERT INTO fact_transaction_case VALUES
            ('{Case1}', 'transfer', 'completed', 8, 'GL001', 'GL-CU-1', {b}, 'ODT', 1000000000, '2026-11-05 02:00:00', '2026-11-25 03:00:00', 0, now64(6)),
            ('{Case2}', 'gift', 'rejected', 3, 'GL002', 'GL-CU-2', {b}, 'ODT', NULL, '2026-11-10 02:00:00', NULL, 0, now64(6)),
            ('{Case3}', 'transfer', 'returned', 3, 'GL001', 'GL-CU-1', {b}, 'ODT', NULL, '2026-11-12 02:00:00', NULL, 0, now64(6)),
            ('{Case4}', 'mortgage', 'verifying', 3, 'GL001', 'GL-CU-1', {b}, 'ODT', 200000000, '2026-11-20 02:00:00', NULL, 1, now64(6)),
            ('{Case5}', 'transfer', 'received', 2, 'GL002', 'GL-CU-2', {b}, 'ODT', NULL, '2026-10-15 02:00:00', NULL, 0, now64(6))
            """);
        var pass = string.Join(", ", new[] { "has_certificate", "no_dispute", "no_seizure", "within_term" }
            .Select(c => $"('{Case1}', '{c}', 'pass', 'transfer', 'completed', 'GL001', 'GL-CU-1', {b}, '2026-11-05 02:00:00', '2026-11-07 02:00:00', now64(6))"));
        await ExecuteAsync($"""
            INSERT INTO fact_verification_result VALUES {pass},
            ('{Case2}', 'no_dispute', 'fail', 'gift', 'rejected', 'GL002', 'GL-CU-2', {b}, '2026-11-10 02:00:00', '2026-11-11 02:00:00', now64(6))
            """);
        await ExecuteAsync($"INSERT INTO fact_revenue VALUES ('00000000-0000-4000-8000-0000000f0001', '{Case1}', 'registration_fee', 'GL001', 5000000, '2026-11-20 03:00:00', now64(6))");
        await ExecuteAsync($"INSERT INTO fact_escrow VALUES ('00000000-0000-4000-8000-000000100001', '{Case1}', 'GL001', 'holding', 100000000, '2026-11-15 03:00:00', now64(6))");
        await ExecuteAsync("INSERT INTO fact_published_price VALUES ('GL001', 'ODT', 100.00, 10000000, '2026-11-25 03:00:00', now64(6))");
        await ExecuteAsync("INSERT INTO agg_digitization_by_unit VALUES ('GL001', 2), ('GL002', 1)");
        await ExecuteAsync("INSERT INTO etl_run VALUES ('lan-chay-gia-lap', '2026-12-01 00:00:00')");
        await ExecuteAsync($"""
            INSERT INTO fact_sync_error VALUES
            ('00000000-0000-4000-8000-000000110001', 'e_area_diff', 'GL001', 'GL-0001', 'open', 2, '2026-11-25 02:00:00', '2026-11-26 03:00:00', 1, now64(6)),
            ('00000000-0000-4000-8000-000000110002', 'e_cert_not_found', 'GL002', 'GL-0002', 'open', 1, '2026-10-15 02:00:00', '2026-10-15 02:00:00', 0, now64(6)),
            ('00000000-0000-4000-8000-000000110003', 'e_other', 'GL001', 'GL-0001', 'resolved', 1, '2026-11-02 02:00:00', '2026-11-03 02:00:00', 0, now64(6))
            """);
    }

    public void Dispose() => _http.Dispose();
}
