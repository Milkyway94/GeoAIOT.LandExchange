using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Gddd.DataScope;

/// <summary>
/// Đặt biến phiên lớp 2 ngay khi EF Core mở hoặc nhận một giao dịch (<c>BeginTransaction</c>,
/// <c>UseTransaction</c>, và giao dịch tự mở của <c>SaveChanges</c> nhiều câu lệnh).
/// </summary>
internal sealed class DataScopeTransactionInterceptor : DbTransactionInterceptor
{
    public static DataScopeTransactionInterceptor Instance { get; } = new();

    public override DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
    {
        Apply(connection, eventData, result);
        return result;
    }

    public override async ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
    {
        await ApplyAsync(connection, eventData, result, cancellationToken).ConfigureAwait(false);
        return result;
    }

    public override DbTransaction TransactionUsed(DbConnection connection, TransactionEventData eventData, DbTransaction result)
    {
        Apply(connection, eventData, result);
        return result;
    }

    public override async ValueTask<DbTransaction> TransactionUsedAsync(
        DbConnection connection, TransactionEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
    {
        await ApplyAsync(connection, eventData, result, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private static void Apply(DbConnection connection, TransactionEventData eventData, DbTransaction transaction)
    {
        if (eventData.Context is ScopedDbContext context)
        {
            DataScopeSession.Apply(connection, transaction, context.DataScope);
        }
    }

    private static Task ApplyAsync(DbConnection connection, TransactionEventData eventData, DbTransaction transaction, CancellationToken cancellationToken) =>
        eventData.Context is ScopedDbContext context
            ? DataScopeSession.ApplyAsync(connection, transaction, context.DataScope, cancellationToken)
            : Task.CompletedTask;
}

/// <summary>
/// Câu lệnh chạy ngoài giao dịch tường minh (truy vấn, <c>SaveChanges</c> một câu lệnh,
/// <c>ExecuteUpdate</c>, SQL thô): tự bọc một giao dịch quanh đúng câu lệnh đó, đặt biến phiên trong
/// giao dịch, xác nhận khi câu lệnh xong (đọc hết hoặc đóng bộ đọc), huỷ khi câu lệnh lỗi. Ngữ cảnh
/// rỗng thì không bọc, không đặt gì: chính sách hàng trả 0 dòng.
/// </summary>
internal sealed class DataScopeCommandInterceptor : DbCommandInterceptor
{
    public static DataScopeCommandInterceptor Instance { get; } = new();

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Begin(command, eventData);
        return result;
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        await BeginAsync(command, eventData, cancellationToken).ConfigureAwait(false);
        return result;
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Begin(command, eventData);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await BeginAsync(command, eventData, cancellationToken).ConfigureAwait(false);
        return result;
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Begin(command, eventData);
        return result;
    }

    public override async ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        await BeginAsync(command, eventData, cancellationToken).ConfigureAwait(false);
        return result;
    }

    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    {
        Commit(eventData.Context);
        return result;
    }

    public override async ValueTask<int> NonQueryExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        await CommitAsync(eventData.Context, cancellationToken).ConfigureAwait(false);
        return result;
    }

    public override object? ScalarExecuted(DbCommand command, CommandExecutedEventData eventData, object? result)
    {
        Commit(eventData.Context);
        return result;
    }

    public override async ValueTask<object?> ScalarExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, object? result, CancellationToken cancellationToken = default)
    {
        await CommitAsync(eventData.Context, cancellationToken).ConfigureAwait(false);
        return result;
    }

    // Không xác nhận được khi bộ đọc còn mở trên cùng kết nối: đóng bộ đọc trước (EF đóng lại lần nữa
    // thì không có tác dụng gì), rồi xác nhận.
    public override InterceptionResult DataReaderClosing(DbCommand command, DataReaderClosingEventData eventData, InterceptionResult result)
    {
        if (Pending(eventData.Context) is not null)
        {
            eventData.DataReader.Close();
            Commit(eventData.Context);
        }

        return result;
    }

    public override async ValueTask<InterceptionResult> DataReaderClosingAsync(
        DbCommand command, DataReaderClosingEventData eventData, InterceptionResult result)
    {
        if (Pending(eventData.Context) is not null)
        {
            await eventData.DataReader.CloseAsync().ConfigureAwait(false);
            await CommitAsync(eventData.Context, CancellationToken.None).ConfigureAwait(false);
        }

        return result;
    }

    public override InterceptionResult DataReaderDisposing(DbCommand command, DataReaderDisposingEventData eventData, InterceptionResult result)
    {
        if (Pending(eventData.Context) is not null)
        {
            eventData.DataReader.Close();
            Commit(eventData.Context);
        }

        return result;
    }

    public override void CommandFailed(DbCommand command, CommandErrorEventData eventData) => Rollback(eventData.Context);

    public override async Task CommandFailedAsync(DbCommand command, CommandErrorEventData eventData, CancellationToken cancellationToken = default) =>
        await RollbackAsync(eventData.Context).ConfigureAwait(false);

    public override void CommandCanceled(DbCommand command, CommandEndEventData eventData) => Rollback(eventData.Context);

    public override async Task CommandCanceledAsync(DbCommand command, CommandEndEventData eventData, CancellationToken cancellationToken = default) =>
        await RollbackAsync(eventData.Context).ConfigureAwait(false);

    private static ScopedDbContext? NeedsAutoTransaction(DbCommand command, CommandEventData eventData)
    {
        if (eventData.Context is not ScopedDbContext context || context.DataScope.Kind == DataScopeKind.None)
        {
            return null;
        }

        if (context.AutoTransaction is not null)
        {
            // Npgsql không chạy hai câu lệnh song song trên một kết nối; tới đây là lỗi dùng DbContext.
            throw new InvalidOperationException("Câu lệnh trước của DbContext chưa kết thúc giao dịch phạm vi dữ liệu.");
        }

        // Giao dịch EF đã biết: biến phiên đặt lúc mở hoặc nhận giao dịch (DataScopeTransactionInterceptor).
        return context.Database.CurrentTransaction is null && command.Transaction is null ? context : null;
    }

    private static void Begin(DbCommand command, CommandEventData eventData)
    {
        var context = NeedsAutoTransaction(command, eventData);
        if (context is null)
        {
            return;
        }

        var transaction = command.Connection!.BeginTransaction();
        context.AutoTransaction = transaction;
        command.Transaction = transaction;
        DataScopeSession.Apply(command.Connection, transaction, context.DataScope);
    }

    private static async Task BeginAsync(DbCommand command, CommandEventData eventData, CancellationToken cancellationToken)
    {
        var context = NeedsAutoTransaction(command, eventData);
        if (context is null)
        {
            return;
        }

        var transaction = await command.Connection!.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        context.AutoTransaction = transaction;
        command.Transaction = transaction;
        await DataScopeSession.ApplyAsync(command.Connection, transaction, context.DataScope, cancellationToken).ConfigureAwait(false);
    }

    private static DbTransaction? Pending(DbContext? context) => (context as ScopedDbContext)?.AutoTransaction;

    private static DbTransaction? Take(DbContext? context)
    {
        if (context is not ScopedDbContext scoped || scoped.AutoTransaction is not { } transaction)
        {
            return null;
        }

        scoped.AutoTransaction = null;
        return transaction;
    }

    private static void Commit(DbContext? context)
    {
        using var transaction = Take(context);
        transaction?.Commit();
    }

    private static async Task CommitAsync(DbContext? context, CancellationToken cancellationToken)
    {
        var transaction = Take(context);
        if (transaction is null)
        {
            return;
        }

        await using (transaction.ConfigureAwait(false))
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    // Huỷ sau khi câu lệnh lỗi: kết nối có thể đã hỏng, lỗi huỷ không được che lỗi gốc của câu lệnh
    // (EF ném tiếp lỗi gốc). Giao dịch chưa xác nhận thì máy chủ tự huỷ khi kết nối đóng.
    private static void Rollback(DbContext? context)
    {
        using var transaction = Take(context);
        try
        {
            transaction?.Rollback();
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException)
        {
        }
    }

    private static async Task RollbackAsync(DbContext? context)
    {
        var transaction = Take(context);
        if (transaction is null)
        {
            return;
        }

        await using (transaction.ConfigureAwait(false))
        {
            try
            {
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is DbException or InvalidOperationException)
            {
            }
        }
    }
}
