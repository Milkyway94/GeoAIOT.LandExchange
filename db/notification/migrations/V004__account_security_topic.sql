-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/notification/migrations/V004__account_security_topic.sql
--
-- Task T2.C3, từ báo cáo T2.4b. ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- Chủ đề account_security cho thông báo an ninh tài khoản (phiên bị người khác thu hồi, QT-SS8;
--    nhận security.session_revoked). Thêm vào chk_notif_topic và chk_nt_topic. Chủ đề này không có
--    trong notification_topics mà công dân bật tắt (identity): thông báo an ninh tài khoản không tắt
--    được.
-- Không đổi content_kind: phát hành, thu hồi mẫu thông báo ghi audit_log nhóm config_change (docs/09
-- mục 9.5, nhóm Cấu hình: "mẫu thông báo"), không ghi content_publication_log, tới khi chốt CC-152 (nơi
-- phục vụ biểu mẫu). Ghi chú phát hành (PublishRequest.publish_note) chỉ lưu trong audit_log.details của
-- thao tác phát hành, không thêm cột (báo cáo T2.4b).
-- Phụ thuộc: notification V001, V003.
-- =============================================================================

SET search_path TO notification, common, public;

ALTER TABLE notification DROP CONSTRAINT chk_notif_topic;
ALTER TABLE notification ADD CONSTRAINT chk_notif_topic CHECK (topic IN
    ('case_state', 'supplement', 'financial', 'area_news', 'account_security'));

ALTER TABLE notification_template DROP CONSTRAINT chk_nt_topic;
ALTER TABLE notification_template ADD CONSTRAINT chk_nt_topic CHECK (topic IN
    ('case_state', 'supplement', 'financial', 'area_news', 'account_security'));


CALL common.transfer_schema_ownership('notification');
