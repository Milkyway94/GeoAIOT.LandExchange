import { ButtonLink, EmptyState } from "@/design";

/** Trang 404 dùng chung hai cổng (docs/07 mục 6.1). */
export default function NotFound() {
  return (
    <main className="nf" id="noi-dung">
      <div className="cd nf__box">
        <EmptyState
          title="Không tìm thấy trang"
          reason="Đường dẫn không tồn tại hoặc trang đã được chuyển. Kiểm tra lại địa chỉ, hoặc quay về trang chủ."
          action={
            <ButtonLink href="/" variant="secondary" size="sm">
              Về trang chủ
            </ButtonLink>
          }
        />
      </div>
    </main>
  );
}
