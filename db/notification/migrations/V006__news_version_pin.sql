-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/notification/migrations/V006__news_version_pin.sql
--
-- Task T4.C2 phần E (từ báo cáo T4.11, CẦN CHỐT T4.11-NEWS-PIN). ĐỀ XUẤT của tài liệu, không phải bản chốt.
-- news_article.is_pinned không theo phiên bản: đổi qua bản nháp (PATCH /admin/news/drafts/{id}) làm đổi trang công
-- khai ngay, không qua người phát hành (AC-006). Đề xuất: ghim là thuộc tính của PHIÊN BẢN. Bản nháp mang
-- is_pinned; khi phát hành (news.publish, người phát hành khác người soạn) service chép is_pinned của phiên bản
-- vào news_article.is_pinned trong cùng giao dịch; thu hồi tin thì news_article.is_pinned = false. Bỏ ghim hay ghim
-- một tin đang phát hành là một phiên bản mới qua đủ hai bước (docs/04 QT-NW13).
-- Dòng có sẵn: phiên bản đang phát hành của mỗi tin nhận is_pinned hiện tại của tin. Cập nhật dòng cũ không chạm
-- ràng buộc nào của bảng phiên bản.
-- Chưa thêm trigger buộc news_article.is_pinned bằng is_pinned của phiên bản đang phát hành, để mã T4.11 đang ghi
-- cột của tin không lỗi ngay; notification-service sửa theo QT-NW13 rồi thêm trigger ở task sau.
-- Phụ thuộc: notification V001.
-- =============================================================================

SET search_path TO notification, common, public;

ALTER TABLE news_article_version ADD COLUMN is_pinned boolean NOT NULL DEFAULT false;
COMMENT ON COLUMN news_article_version.is_pinned IS
  'Ghim lên đầu chuyên trang khi phiên bản này được phát hành (T4.C2, đề xuất; QT-NW13).';

UPDATE news_article_version v
   SET is_pinned = a.is_pinned
  FROM news_article a
 WHERE a.id = v.article_id
   AND a.published_version_no = v.version_no
   AND a.is_pinned;

CALL common.transfer_schema_ownership('notification');
