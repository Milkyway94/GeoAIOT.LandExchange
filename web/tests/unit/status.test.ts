import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import { CASE_STATES, caseStateView, LISTING_STATUSES, listingStatusView } from "@/design";

const repoRoot = resolve(__dirname, "..", "..", "..");

/** Đọc giá trị một enum PostgreSQL từ migration — nguồn chuẩn enum (CLAUDE.md). */
function readEnum(migration: string, name: string): string[] {
  const sql = readFileSync(resolve(repoRoot, migration), "utf8");
  const m = new RegExp(`CREATE TYPE ${name} AS ENUM \\(([^;]+)\\);`).exec(sql);
  if (!m?.[1]) throw new Error(`Không thấy enum ${name} trong ${migration}`);
  return [...m[1].matchAll(/'([a-z_]+)'/g)].map((x) => x[1] as string);
}

describe("bảng ánh xạ case_state", () => {
  it("khớp đúng thứ tự enum case_state trong db/common/migrations", () => {
    expect([...CASE_STATES]).toEqual(readEnum("db/common/migrations/V001__init.sql", "case_state"));
  });

  it("mỗi trạng thái có nhãn tiếng Việt khác rỗng", () => {
    for (const s of CASE_STATES) {
      expect(caseStateView(s, "transfer").label.length).toBeGreaterThan(0);
    }
  });

  it("published của hình thức không rao bán hiển thị 'Đã duyệt, chờ công chứng'", () => {
    for (const t of ["gift", "mortgage", "inheritance", "lease"] as const) {
      expect(caseStateView("published", t).label).toBe("Đã duyệt, chờ công chứng");
    }
    expect(caseStateView("published", "transfer").label).toBe("Đang công bố tin");
  });

  it("phân biệt rejected và returned về nhãn và giải thích", () => {
    const rejected = caseStateView("rejected", "transfer");
    const returned = caseStateView("returned", "transfer");
    expect(rejected.label).toBe("Bị từ chối");
    expect(returned.label).toBe("Bị trả lại");
    expect(rejected.hint).toMatch(/khiếu nại trong 30 ngày/);
    expect(returned.hint).toMatch(/nộp hồ sơ mới/);
    expect(rejected.tone).not.toBe(returned.tone);
  });
});

describe("bảng ánh xạ listing_status", () => {
  it("khớp enum listing_status trong db/transaction/migrations", () => {
    expect([...LISTING_STATUSES]).toEqual(readEnum("db/transaction/migrations/V001__init.sql", "listing_status"));
  });

  it("mỗi giá trị có nhãn", () => {
    for (const s of LISTING_STATUSES) expect(listingStatusView(s).label.length).toBeGreaterThan(0);
  });
});
