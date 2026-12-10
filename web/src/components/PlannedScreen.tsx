import { EmptyState } from "@/design";
import type { ScreenInfo } from "@/layout/routes";

interface PlannedScreenProps {
  screen: ScreenInfo;
  variant: "citizen" | "admin";
}

/**
 * Giữ chỗ cho màn chưa dựng trong khung T1.5: route đã có để điều hướng không dẫn tới trang lỗi,
 * nội dung nói thật là chưa dựng. Không giả lập chức năng.
 */
export function PlannedScreen({ screen, variant }: PlannedScreenProps) {
  if (variant === "admin") {
    return (
      <div className="cd a-block">
        <EmptyState
          title="Màn hình này chưa được dựng"
          reason={`${screen.code} · ${screen.title} — dựng theo thiết kế ${screen.artboard} ở task sau của kế hoạch thực thi.`}
        />
      </div>
    );
  }
  const empty = (
    <EmptyState
      title="Trang này chưa mở"
      reason="Chức năng đang được xây dựng trên sàn và chưa nhận thao tác. Bạn có thể quay lại trang chủ để tra cứu thông tin khác."
    />
  );
  return (
    <>
      <div className="c-page-head">
        <h1 className="c-page-title">{screen.title}</h1>
      </div>
      <section className="c-section">
        <div className="cd">{empty}</div>
      </section>
    </>
  );
}
