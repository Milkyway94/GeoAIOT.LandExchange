import { ButtonLink, EmptyState } from "@/design";
import { currentPortal } from "@/lib/env";

/** Trang 404 dùng chung hai cổng (docs/07 mục 6.1). */
export default function NotFound() {
  // admin-web chỉ phục vụ /admin: trang chủ của đơn vị đó là /admin, không phải trang chủ công dân.
  const home = currentPortal() === "admin" ? "/admin" : "/";
  return (
    <main className="nf" id="noi-dung">
      <div className="cd nf__box">
        <EmptyState
          title="Không tìm thấy trang"
          reason="Đường dẫn không tồn tại hoặc trang đã được chuyển. Kiểm tra lại địa chỉ, hoặc quay về trang chủ."
          action={
            <ButtonLink href={home} variant="secondary" size="sm">
              Về trang chủ
            </ButtonLink>
          }
        />
      </div>
    </main>
  );
}
