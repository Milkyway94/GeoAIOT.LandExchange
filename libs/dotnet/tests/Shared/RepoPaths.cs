namespace Gddd.Testing;

/// <summary>Đường dẫn tới hợp đồng trong kho (contracts/, db/, docs/), tìm ngược từ thư mục chạy kiểm thử.</summary>
internal static class RepoPaths
{
    private static readonly Lazy<string> RootValue = new(FindRoot);

    public static string Root => RootValue.Value;

    public static string Contracts => Path.Combine(Root, "contracts");

    public static string Db => Path.Combine(Root, "db");

    public static string Docs => Path.Combine(Root, "docs");

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "contracts"))
                && File.Exists(Path.Combine(dir.FullName, "db", "nap-thu.sh")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Không tìm thấy gốc kho (thư mục có contracts/ và db/nap-thu.sh).");
    }
}
