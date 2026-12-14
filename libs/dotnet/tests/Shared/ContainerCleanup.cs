namespace Gddd.Testing;

/// <summary>
/// Dọn container Testcontainers ở cuối lớp kiểm thử. Khi máy tải nặng (nhiều dự án kiểm thử chạy song song,
/// Compose dev đang chạy), lời gọi Docker API dừng, xoá container có lúc lỗi socket hoặc quá hạn: xUnit báo
/// "Test Class Cleanup Failure" dù mọi kiểm thử đã đạt (T2.12). Dọn là việc sau khẳng định, không phải điều
/// kiện của kiểm thử: thử lại có giãn cách, vẫn lỗi thì ghi stderr và bỏ qua; container sót được bộ dọn tài
/// nguyên của Testcontainers (Ryuk) xoá khi phiên kiểm thử kết thúc.
/// </summary>
internal static class ContainerCleanup
{
    private const int Attempts = 3;

    private static readonly TimeSpan BaseDelay = TimeSpan.FromSeconds(2);

    public static async ValueTask DisposeQuietlyAsync(IAsyncDisposable container, string name)
    {
        ArgumentNullException.ThrowIfNull(container);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await container.DisposeAsync();
                return;
            }
#pragma warning disable CA1031 // Dọn sau kiểm thử: mọi lỗi Docker API đều chỉ ghi lại, không làm hỏng lớp kiểm thử.
            catch (Exception ex) when (attempt < Attempts)
            {
                await Console.Error.WriteLineAsync($"Dọn container {name} lỗi lần {attempt}, thử lại: {ex.GetType().Name}: {ex.Message}");
                await Task.Delay(BaseDelay * attempt);
            }
            catch (Exception ex)
            {
                await Console.Error.WriteLineAsync($"Dọn container {name} lỗi sau {Attempts} lần, để Ryuk xoá: {ex.GetType().Name}: {ex.Message}");
                return;
            }
#pragma warning restore CA1031
        }
    }
}
