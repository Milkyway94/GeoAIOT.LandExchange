import { COMPLAINT_TYPES, parseComplaintType, validateComplaint } from "@/features/complaints/complaintView";
import { parseArticle, readLegalKey, splitHeading } from "@/features/legal/legalView";
import { parseCallback } from "@/features/session/vneid";
import { precheckGate } from "@/features/submit/submitView";
import { ROUTES, safeReturnRoute } from "@/layout/routes";

describe("safeReturnRoute", () => {
  test("giữ đường dẫn nội bộ", () => {
    expect(safeReturnRoute("/ho-so/GL-HS-0001")).toBe("/ho-so/GL-HS-0001");
  });
  test.each(["https://ke-gia.vn", "//ke-gia.vn", "/%2F%2Fke-gia.vn", "/javascript:alert(1)", "\\\\x", ""])("chặn đường dẫn ra ngoài %s", (v) => {
    expect(safeReturnRoute(v)).toBe(ROUTES.dashboard);
  });
});

describe("parseCallback", () => {
  test("đọc code và state từ địa chỉ quay về", () => {
    expect(parseCallback("sangddcantho://dang-nhap/xu-ly?code=abc&state=xyz")).toEqual({ code: "abc", state: "xyz" });
  });
  test("thiếu state thì null", () => {
    expect(parseCallback("sangddcantho://dang-nhap/xu-ly?code=abc")).toBeNull();
    expect(parseCallback("sangddcantho://dang-nhap/xu-ly")).toBeNull();
  });
});

describe("precheckGate", () => {
  test("manual_check không bao giờ tính là đạt, không chặn", () => {
    const g = precheckGate({
      conditions: [
        { clause_no: 1, result: "pass" },
        { clause_no: 2, result: "manual_check" },
        { clause_no: 3, result: "pass" },
        { clause_no: 4, result: "pending" },
      ],
      supplementary_checks: [{ check_code: "no_rights_restriction", result: "pass" }],
    } as never);
    expect(g).toEqual({ blocked: false, undetermined: 2, passed: 2 });
  });
  test("kiểm bổ sung thứ năm không đạt thì chặn gửi", () => {
    const g = precheckGate({
      conditions: [1, 2, 3, 4].map((n) => ({ clause_no: n, result: "pass" })),
      supplementary_checks: [{ check_code: "no_rights_restriction", result: "fail" }],
    } as never);
    expect(g.blocked).toBe(true);
    expect(g.passed).toBe(4);
  });
});

describe("phản ánh, khiếu nại", () => {
  test("ba loại văn bản theo enum complaint_type", () => {
    expect(COMPLAINT_TYPES.map((t) => t.type)).toEqual(["feedback", "appeal", "denunciation"]);
  });
  test("loai lạ quay về phản ánh", () => {
    expect(parseComplaintType("appeal")).toBe("appeal");
    expect(parseComplaintType("khac")).toBe("feedback");
    expect(parseComplaintType(undefined)).toBe("feedback");
  });
  test("bắt buộc tiêu đề, nội dung đủ dài và lời cam đoan", () => {
    expect(validateComplaint({ type: "feedback", caseId: null, title: "", content: "ngắn", declared: false })).toEqual({
      title: "Nhập tiêu đề.",
      content: "Nội dung tối thiểu 20 ký tự để cơ quan xử lý được.",
      declared: "Cần cam đoan nội dung trước khi gửi.",
    });
    expect(validateComplaint({ type: "appeal", caseId: null, title: "Hồ sơ bị từ chối", content: "Tôi không đồng ý với lý do từ chối hồ sơ.", declared: true })).toEqual({});
  });
});

describe("văn bản pháp lý", () => {
  test("tách mục theo ## và số điều", () => {
    const s = parseArticle("## 1. Phạm vi áp dụng\nDòng một\ndòng hai\n\nĐoạn hai\n## 2. Tài khoản\nNội dung");
    expect(s).toHaveLength(2);
    expect(s[0]?.paragraphs).toEqual(["Dòng một dòng hai", "Đoạn hai"]);
    expect(splitHeading(s[0]?.heading ?? "")).toEqual({ no: "1", text: "Phạm vi áp dụng" });
    expect(splitHeading("Lời mở đầu")).toEqual({ no: null, text: "Lời mở đầu" });
  });
  test("slug lạ mở điều khoản sử dụng", () => {
    expect(readLegalKey("chinh-sach-bao-mat")).toBe("chinh-sach-bao-mat");
    expect(readLegalKey("x")).toBe("dieu-khoan-su-dung");
  });
});
