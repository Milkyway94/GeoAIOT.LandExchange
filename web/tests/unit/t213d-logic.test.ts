import { describe, expect, it, vi } from "vitest";
import { ApiError } from "@/api/errors";
import { bindingDraftErrors, buildBindingCreate, canDeclareFor, declareIssueText, isUsable, type SignerBinding } from "@/features/admin/users/signerBindings";
import { listingHeading, type ListingSummary } from "@/features/public/listing/ListingCard";
import {
  buildSignedObject,
  formatCountdown,
  normalizeTargetVersion,
  outcomeOf,
  runRemoteSigning,
  secondsLeft,
  SigningError,
  signingFailureText,
  type SigningRequest,
  type SigningTransport,
} from "@/features/signing/remoteSigning";
import { submitSignedObject } from "@/features/citizen/shared/CaseSubmitSigning";
import { canonical } from "@/mocks/handlers-signing";

const T0 = Date.parse("2026-12-13T10:00:00+07:00");

function req(p: Partial<SigningRequest> = {}): SigningRequest {
  return {
    id: "r1",
    status: "pending",
    action_code: "case.reject",
    target_type: "transaction_case",
    target_id: "c1",
    signed_digest: "a".repeat(64),
    expires_at: new Date(T0 + 5 * 60_000).toISOString(),
    created_at: new Date(T0).toISOString(),
    poll_after_seconds: 2,
    ...p,
  };
}

function transport(create: () => Promise<SigningRequest>, polls: (() => Promise<SigningRequest>)[]): SigningTransport & { gets: number } {
  const t = {
    gets: 0,
    create: vi.fn(create),
    get: vi.fn(async () => {
      const next = polls[t.gets];
      t.gets += 1;
      if (!next) throw new Error("hết kịch bản");
      return next();
    }),
  };
  return t;
}

const noWait = vi.fn(async () => undefined);
const INPUT = { signed_object: buildSignedObject({ actionCode: "case.reject", targetType: "transaction_case", targetId: "c1", ifMatch: "4", body: { reject_reason_code: "x" } }) };

describe("đối tượng được ký (docs/09 mục 9.4a)", () => {
  it("chuẩn hoá If-Match: bỏ W/, nháy kép; rỗng là null; số 0 đứng đầu bị từ chối", () => {
    expect(normalizeTargetVersion('W/"3"')).toBe("3");
    expect(normalizeTargetVersion(" 12 ")).toBe("12");
    expect(normalizeTargetVersion(4)).toBe("4");
    expect(normalizeTargetVersion("")).toBeNull();
    expect(normalizeTargetVersion(null)).toBeNull();
    expect(() => normalizeTargetVersion('"007"')).toThrow();
    expect(() => normalizeTargetVersion("*")).toThrow();
  });

  it("body bỏ khối signature và trường undefined", () => {
    const o = buildSignedObject({ actionCode: "case.approve", targetType: "transaction_case", targetId: "c", ifMatch: '"2"', body: { a: 1, note: undefined, signature: { x: 1 } } });
    expect(o).toEqual({ action_code: "case.approve", target_type: "transaction_case", target_id: "c", target_version: "2", body: { a: 1 } });
  });

  it("bước gửi hồ sơ ký case.submit, target_version null, thân chỉ có cam đoan", () => {
    expect(submitSignedObject("h1")).toEqual({
      action_code: "case.submit",
      target_type: "transaction_case",
      target_id: "h1",
      target_version: null,
      body: { confirm_declaration: true },
    });
  });
});

describe("thăm dò yêu cầu ký (QT-SR6)", () => {
  it("pending rồi signed: trả signature_id, certificate_serial của nhà cung cấp; chờ theo poll_after_seconds", async () => {
    const t = transport(async () => req(), [async () => req({ poll_after_seconds: 3 }), async () => req({ status: "signed", signature_id: "sig-1", certificate_serial: "5a3f", signed_at: "2026-12-13T03:01:00Z" })]);
    const updates: string[] = [];
    const wait = vi.fn(async () => undefined);
    const sig = await runRemoteSigning(t, INPUT, { wait, onUpdate: (r) => updates.push(r.status), idempotencyKey: "k1" });
    expect(sig).toEqual({ signature_id: "sig-1", certificate_serial: "5a3f", signed_at: "2026-12-13T03:01:00Z" });
    expect(t.create).toHaveBeenCalledWith(INPUT, "k1");
    expect(wait.mock.calls.map((c) => (c as unknown[])[0])).toEqual([2000, 3000]);
    expect(updates).toEqual(["pending", "pending", "signed"]);
  });

  it.each([
    ["declined_by_signer", "rejected", "declined"],
    ["provider_rejected", "rejected", "provider_rejected"],
    ["provider_mismatch", "rejected", "provider_mismatch"],
    ["expired_unconfirmed", "expired", "expired"],
  ] as const)("%s → lỗi %s", async (reason, status, kind) => {
    const t = transport(async () => req(), [async () => req({ status, status_reason: reason, poll_after_seconds: null })]);
    await expect(runRemoteSigning(t, INPUT, { wait: noWait })).rejects.toMatchObject({ name: "SigningError", kind });
  });

  it("422 SIGNER_CERTIFICATE_NOT_REGISTERED khi tạo → not_registered; 502 → unavailable; lỗi khác giữ nguyên", async () => {
    const notReg = transport(async () => Promise.reject(new ApiError(422, "m", "SIGNER_CERTIFICATE_NOT_REGISTERED")), []);
    await expect(runRemoteSigning(notReg, INPUT, { wait: noWait })).rejects.toMatchObject({ kind: "not_registered" });
    const down = transport(async () => Promise.reject(new ApiError(502, "m", "INTEGRATION_UNAVAILABLE")), []);
    await expect(runRemoteSigning(down, INPUT, { wait: noWait })).rejects.toMatchObject({ kind: "unavailable" });
    const forbidden = new ApiError(403, "m", "PERMISSION_DENIED");
    const other = transport(async () => Promise.reject(forbidden), []);
    await expect(runRemoteSigning(other, INPUT, { wait: noWait })).rejects.toBe(forbidden);
  });

  it("502 khi thăm dò: còn hạn thì thăm dò tiếp; quá expires_at thì unavailable", async () => {
    const down = () => Promise.reject(new ApiError(502, "m", "INTEGRATION_UNAVAILABLE"));
    const ok = transport(async () => req(), [down, async () => req({ status: "signed", signature_id: "s", certificate_serial: "c" })]);
    await expect(runRemoteSigning(ok, INPUT, { wait: noWait, now: () => T0 })).resolves.toMatchObject({ signature_id: "s" });
    const late = transport(async () => req(), [down]);
    await expect(runRemoteSigning(late, INPUT, { wait: noWait, now: () => T0 + 6 * 60_000 })).rejects.toMatchObject({ kind: "unavailable" });
  });

  it("dừng chờ (abort) → cancelled, không thăm dò nữa", async () => {
    const t = transport(async () => req(), []);
    const c = new AbortController();
    c.abort();
    await expect(runRemoteSigning(t, INPUT, { signal: c.signal })).rejects.toMatchObject({ kind: "cancelled" });
    expect(t.get).not.toHaveBeenCalled();
  });

  it("signed mà thiếu signature_id thì không dùng được (không bao giờ tự sinh mã)", () => {
    expect(() => outcomeOf(req({ status: "signed", signature_id: null, certificate_serial: "c" }))).toThrow(SigningError);
  });

  it("đếm ngược thời gian còn lại", () => {
    expect(secondsLeft(new Date(T0 + 125_500).toISOString(), T0)).toBe(126);
    expect(secondsLeft(new Date(T0 - 1000).toISOString(), T0)).toBe(0);
    expect(formatCountdown(126)).toBe("2:06");
    expect(formatCountdown(0)).toBe("0:00");
  });

  it("câu lỗi chưa có chứng thư khác nhau giữa cán bộ và công dân", () => {
    expect(signingFailureText("not_registered", "officer")).toMatch(/quản trị hệ thống khai chứng thư/);
    expect(signingFailureText("not_registered", "citizen")).toBe("Chưa có chứng thư số cá nhân dùng được để ký. Vui lòng đăng ký chứng thư số rồi thử lại.");
  });
});

describe("giả lập so đối tượng được ký", () => {
  it("tuần tự hoá sắp khoá, bỏ undefined", () => {
    expect(canonical({ b: 1, a: { d: [1, "x"], c: null }, z: undefined })).toBe('{"a":{"c":null,"d":[1,"x"]},"b":1}');
  });
});

describe("khai chứng thư cán bộ (QT-SB1–QT-SB5)", () => {
  it("kiểm trường theo lược đồ SignerBindingCreate", () => {
    expect(Object.keys(bindingDraftErrors({ providerCode: "CA", providerSignerRef: " ", declareReason: "" })).sort()).toEqual([
      "declareReason",
      "providerCode",
      "providerSignerRef",
    ]);
    expect(bindingDraftErrors({ providerCode: "ca_mock", providerSignerRef: "a@b", declareReason: "VB 01" })).toEqual({});
    expect(buildBindingCreate("o1", { providerCode: " ca_mock ", providerSignerRef: " a@b ", declareReason: " VB 01 " })).toEqual({
      officer_id: "o1",
      provider_code: "ca_mock",
      provider_signer_ref: "a@b",
      declare_reason: "VB 01",
    });
  });

  it("không khai cho chính mình", () => {
    expect(canDeclareFor("a", "a")).toBe(false);
    expect(canDeclareFor("a", "b")).toBe(true);
    expect(canDeclareFor(undefined, "b")).toBe(false);
  });

  it("dòng dùng được là active và còn hiệu lực; mã lý do lạ hiện nguyên mã", () => {
    const b = { status: "active", certificate_valid_to: new Date(T0 + 1000).toISOString() } as SignerBinding;
    expect(isUsable(b, T0)).toBe(true);
    expect(isUsable({ ...b, status: "revoked" }, T0)).toBe(false);
    expect(isUsable(b, T0 + 2000)).toBe(false);
    expect(declareIssueText("certificate_revoked")).toBe("Chứng thư đã bị thu hồi.");
    expect(declareIssueText("x_y")).toMatch(/x_y/);
  });
});

describe("G14: tiêu đề tin khi land_type thiếu name", () => {
  const base = { id: "l", title: "Tin rao bán giả lập", area_m2: 100 } as ListingSummary;
  it("không bao giờ hiện undefined", () => {
    expect(listingHeading({ ...base, land_type: { code: "ODT" } })).toBe("Tin rao bán giả lập");
    expect(listingHeading({ ...base, land_type: { code: "ODT" } }, [{ code: "ODT", name: "Đất ở tại đô thị" } as never])).toMatch(/^Đất ở tại đô thị — 100/);
    expect(listingHeading({ ...base, land_type: { code: "ODT", name: "Đất ở tại đô thị" } })).toMatch(/^Đất ở tại đô thị — /);
    expect(listingHeading({ ...base, land_type: { code: "ODT", name: "" } })).not.toContain("undefined");
  });
});
