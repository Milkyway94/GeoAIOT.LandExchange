-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/notification/migrations/V007__news_pin_follows_version.sql
--
-- Task T4.C3 (tiếp V006, docs/04 QT-NW13). ĐỀ XUẤT của tài liệu, không phải bản chốt.
-- news_article.is_pinned là giá trị đang hiển thị trên trang công khai; nó phải bằng is_pinned của phiên bản đang
-- phát hành, để ghim không đổi được ngoài bước phát hành hai người (AC-006). Quy tắc:
--   - news_article.status = 'published': is_pinned = news_article_version.is_pinned của published_version_no;
--   - status khác (draft, withdrawn): is_pinned = false (tin chưa phát hành hoặc đã thu hồi không ghim).
--   - news_article_version.is_pinned không đổi được khi phiên bản đã rời trạng thái nháp.
-- notification-service (T4.11 sửa theo T4.C2) đã ghi đúng thứ tự: cập nhật phiên bản trước, rồi tin; tạo tin mới
-- với is_pinned = false; thu hồi đặt false. Dòng có sẵn được chuẩn hoá trước khi tạo trigger.
-- Trigger tách theo sự kiện INSERT, UPDATE (cùng quy ước với các trigger khác trong db/).
-- Phụ thuộc: notification V001, V006.
-- =============================================================================

SET search_path TO notification, common, public;

-- Chuẩn hoá dòng có sẵn (tương thích dữ liệu ghi bởi mã trước T4.C2).
UPDATE news_article a
   SET is_pinned = v.is_pinned
  FROM news_article_version v
 WHERE a.status = 'published'
   AND v.article_id = a.id
   AND v.version_no = a.published_version_no
   AND a.is_pinned IS DISTINCT FROM v.is_pinned;

UPDATE news_article
   SET is_pinned = false
 WHERE status <> 'published'
   AND is_pinned;

CREATE OR REPLACE FUNCTION guard_news_article_pin() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
  v_pin boolean;
BEGIN
  IF NEW.status = 'published' THEN
    SELECT v.is_pinned INTO v_pin
      FROM notification.news_article_version v
     WHERE v.article_id = NEW.id
       AND v.version_no = NEW.published_version_no;
    IF NOT FOUND THEN
      RAISE EXCEPTION 'Tin %: không tìm thấy phiên bản đang phát hành %', NEW.id, NEW.published_version_no
        USING ERRCODE = 'check_violation';
    END IF;
    IF NEW.is_pinned IS DISTINCT FROM v_pin THEN
      RAISE EXCEPTION 'Tin %: is_pinned phải bằng ghim của phiên bản đang phát hành % (QT-NW13)',
        NEW.id, NEW.published_version_no USING ERRCODE = 'check_violation';
    END IF;
  ELSIF NEW.is_pinned THEN
    RAISE EXCEPTION 'Tin %: chưa phát hành hoặc đã thu hồi thì không ghim (QT-NW13)', NEW.id
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_na_pin_follows_version_ins BEFORE INSERT ON news_article
  FOR EACH ROW EXECUTE FUNCTION guard_news_article_pin();
CREATE TRIGGER trg_na_pin_follows_version_upd BEFORE UPDATE ON news_article
  FOR EACH ROW EXECUTE FUNCTION guard_news_article_pin();

CREATE OR REPLACE FUNCTION guard_news_version_pin_frozen() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF OLD.status <> 'draft' AND NEW.is_pinned IS DISTINCT FROM OLD.is_pinned THEN
    RAISE EXCEPTION 'Phiên bản tin %@v% đã phát hành hoặc thu hồi: không đổi ghim, tạo bản nháp mới (QT-NW13)',
      OLD.article_id, OLD.version_no USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_nav_pin_frozen BEFORE UPDATE ON news_article_version
  FOR EACH ROW EXECUTE FUNCTION guard_news_version_pin_frozen();

COMMENT ON COLUMN news_article.is_pinned IS
  'Giá trị ghim đang hiển thị công khai: bằng news_article_version.is_pinned của phiên bản đang phát hành; false khi chưa phát hành hoặc đã thu hồi (T4.C3, đề xuất; QT-NW13).';

CALL common.transfer_schema_ownership('notification');
