// Ánh xạ enum listing_status (db/transaction/migrations/V001__init.sql) sang nhãn và sắc thái.
// Nhãn theo docs/03 (bảng listing) và Main.dc.html ("Đã xác minh", "Chờ xác minh").
import type { components } from "@/api/generated/transaction-service";
import type { BadgeTone } from "./caseState";

export type ListingStatus = components["schemas"]["ListingStatus"];

export const LISTING_STATUSES: readonly ListingStatus[] = [
  "pending_verification",
  "published",
  "deposited",
  "completed",
  "delisted",
  "expired",
  "restricted",
] as const;

const VIEW: Record<ListingStatus, { label: string; tone: BadgeTone }> = {
  pending_verification: { label: "Chờ xác minh", tone: "i" },
  // Tin chỉ được công bố sau khi đạt đủ 4 điều kiện Điều 55 (docs/01).
  published: { label: "Đã xác minh", tone: "ok" },
  deposited: { label: "Đã đặt cọc", tone: "i" },
  completed: { label: "Đã hoàn tất", tone: "ok" },
  delisted: { label: "Đã gỡ tin", tone: "m" },
  expired: { label: "Hết hạn", tone: "m" },
  restricted: { label: "Bị hạn chế quyền", tone: "e" },
};

export function listingStatusView(status: ListingStatus): { label: string; tone: BadgeTone } {
  return VIEW[status];
}
