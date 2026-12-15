using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Transaction.Application;
using Transaction.Domain;
using Transaction.Infrastructure;

namespace Transaction.Integration.Tests;

/// <summary>
/// Task T4.24: occurred_at của case_state_history tăng ngặt theo thứ tự ghi của hồ sơ dù đồng hồ treo tường lùi giữa các bước
/// (systemd-timesyncd trên WSL2 bước lùi khoảng 2 giây mỗi chu kỳ đồng bộ; NTP môi trường thật cũng có thể bước lùi).
/// decision_issued_at, completed_at (QT-RT8) và "dòng mới nhất" của hồ sơ suy từ occurred_at nên phải theo thứ tự ghi.
/// </summary>
public sealed class T424Tests(ServiceFixture fixture)
{
    [Fact]
    public async Task CaseHistory_WallClockStepsBack_DecisionBeforeCompletion_HistoryInWriteOrder()
    {
        var (id, _, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var caseId = Guid.Parse(id);
        var clock = new SteppingClock();
        await using var factory = fixture.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(clock);
        }));

        // Mỗi bước một lệnh riêng (phạm vi DI, giao dịch riêng); đồng hồ lùi thêm 2 giây trước mỗi bước.
        (CaseState To, string Action)[] steps =
        [
            (CaseState.Received, "receive"),
            (CaseState.Verifying, "assign"),
            (CaseState.Published, "approve"),
            (CaseState.Published, "note"),
            (CaseState.ContractSigning, "notarize"),
            (CaseState.Registering, "register"),
            (CaseState.Completed, "complete"),
        ];
        foreach (var (to, action) in steps)
        {
            clock.Offset -= TimeSpan.FromSeconds(2);
            await StepAsync(factory, caseId, to, action);
        }

        var access = await T45Tests.AccessContextAsync(fixture, id);
        Assert.NotNull(access.CompletedAt);
        Assert.NotNull(access.DecisionIssuedAt);
        Assert.True(access.DecisionIssuedAt.ToDateTimeOffset() <= access.CompletedAt.ToDateTimeOffset(),
            $"decision_issued_at {access.DecisionIssuedAt} sau completed_at {access.CompletedAt}");

        // Thứ tự theo occurred_at là thứ tự ghi (occurred_at tăng ngặt, không trùng).
        var byTime = await fixture.ScalarAsync<string>(
            "SELECT string_agg(action_code, ',' ORDER BY occurred_at) FROM \"transaction\".case_state_history WHERE case_id = @id", ("id", caseId));
        Assert.Equal("submit,receive,assign,approve,note,notarize,register,complete", byTime);
        // Id UUIDv7 sinh từ cùng mốc: 48 bit đầu (mili giây Unix) khớp occurred_at của dòng. Trong cùng mili giây phần
        // còn lại của UUIDv7 là ngẫu nhiên nên thứ tự ghi đọc theo occurred_at, không theo id.
        Assert.Equal(0L, await fixture.ScalarAsync<long>(
            """
            SELECT count(*) FROM "transaction".case_state_history
            WHERE case_id = @id
              AND ('x' || substr(replace(id::text, '-', ''), 1, 12))::bit(48)::bigint
                  <> floor(extract(epoch FROM occurred_at) * 1000)::bigint
            """, ("id", caseId)));

        // Mốc trên hồ sơ lấy từ cùng dòng lịch sử nên cũng theo thứ tự ghi.
        Assert.True(await fixture.ScalarAsync<bool>(
            "SELECT submitted_at < received_at AND received_at < published_at AND published_at < completed_at FROM shared.transaction_case WHERE id = @id",
            ("id", caseId)));
    }

    private static async Task StepAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory, Guid caseId, CaseState to, string action)
    {
        await using var scope = SystemScopes.Create(factory.Services.GetRequiredService<IServiceScopeFactory>(), "t424-test");
        var db = scope.ServiceProvider.GetRequiredService<ITransactionDb>();
        var workflow = scope.ServiceProvider.GetRequiredService<CaseWorkflow>();
        var c = await db.Cases.FirstAsync(x => x.Id == caseId, TestContext.Current.CancellationToken);
        if (action == "note")
        {
            await workflow.AddHistoryAsync(c, "note", "Ghi chú kiểm thử đồng hồ lùi (giả lập).", true, false, TestContext.Current.CancellationToken);
            c.Version++;
        }
        else
        {
            var settings = await CaseSettings.LoadAsync(db, TestContext.Current.CancellationToken);
            // chk_csh_signature: approve bắt buộc mã chữ ký số (giá trị giả lập).
            var input = new TransitionInput { SignatureId = action == "approve" ? "sig-gia-lap-t424" : null };
            await workflow.TransitionAsync(c, to, action, settings, input, TestContext.Current.CancellationToken);
        }

        await db.SaveAsync(TestContext.Current.CancellationToken);
    }
}
