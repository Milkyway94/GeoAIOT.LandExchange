-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/notification/migrations/V005__officer_deadline_topics.sql
--
-- Task T4.C2 phần E (từ báo cáo T4.11 notification-service). ĐỀ XUẤT của tài liệu, không phải bản chốt.
-- chk_notif_topic và chk_nt_topic thêm hai chủ đề nhắc hạn gửi CÁN BỘ:
--   privacy_request  nhắc hạn, quá hạn 72 giờ của yêu cầu chủ thể dữ liệu (privacy_request.due_soon, .overdue;
--                    T4.11 tạm ghi case_state).
--   periodic_report  kỳ báo cáo định kỳ quá hạn nộp (periodic_report.overdue, docs/04 QT-PP7, task T4.C2).
-- Hai chủ đề này không nằm trong notification_topics mà công dân bật tắt (identity): thông báo nghĩa vụ thời hạn
-- của cán bộ không tắt được.
-- Phụ thuộc: notification V004.
-- =============================================================================

SET search_path TO notification, common, public;

ALTER TABLE notification DROP CONSTRAINT chk_notif_topic;
ALTER TABLE notification ADD CONSTRAINT chk_notif_topic CHECK (topic IN
    ('case_state', 'supplement', 'financial', 'area_news', 'account_security', 'privacy_request', 'periodic_report'));

ALTER TABLE notification_template DROP CONSTRAINT chk_nt_topic;
ALTER TABLE notification_template ADD CONSTRAINT chk_nt_topic CHECK (topic IN
    ('case_state', 'supplement', 'financial', 'area_news', 'account_security', 'privacy_request', 'periodic_report'));

CALL common.transfer_schema_ownership('notification');
