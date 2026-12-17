# notification-service

Service Go (bảng 13.3) gửi thông báo theo mẫu có phiên bản qua Zalo, SMS, thư điện tử và trong
ứng dụng (docs/02 mục 4; task T2.4, T2.4b). Không quyết định khi nào có việc xảy ra: nhận tác vụ trên
RabbitMQ, nghe sự kiện trên Kafka.

## Luồng

```
service nguồn ──tác vụ──▶ RabbitMQ gddd.tasks ─┬─ notification.dispatch.zalo   ─▶ Zalo ZNS (giả lập infra/mocks/zalo)
                                               ├─ notification.dispatch.sms    ─▶ SMS brandname (giả lập infra/mocks/sms)
Kafka gddd.domain.case ─────▶ events ─tác vụ──┤─ notification.dispatch.email  ─▶ SMTP (mailpit ở dev)
Kafka gddd.domain.security ─▶ events ─tác vụ──┤
Kafka gddd.domain.privacy_request ─▶ events ──┤
Kafka gddd.domain.periodic_report ─▶ events ──└─ notification.dispatch.in_app ─▶ chỉ ghi bảng notification
                                                 sai schema, lỗi dữ liệu, hoặc lỗi quá 1 + 5 lần giao ─▶ gddd.tasks.dlq
```

Mỗi tác vụ: kiểm thân theo `contracts/events/tasks/notification.dispatch.v1.schema.json` (bản sao
nhúng ở `internal/dispatch/contract/`, kiểm thử đòi trùng từng byte với hợp đồng), chọn phiên bản mẫu
đang phát hành (hoặc phiên bản ghim) từ `notification_template_version`, dựng nội dung, ghi khoá vào
`notification_dedup_key` rồi dòng `notification` kèm `template_version_no` trong cùng giao dịch, gửi qua
kênh với `notification.id` làm khoá chống trùng phía nhà cung cấp, ghi `sent` hoặc `failed` + `retry_count`.

Sự kiện:

- `case.state_changed`, `case.supplement_requested`, `case.rejected`: mọi công dân là bên của hồ sơ
  (CaseAccessService) nhận trong ứng dụng; kênh ngoài theo `GetCitizenContactPreferences` (kênh công dân
  chọn ∩ kênh của mẫu, chủ đề mẫu thuộc chủ đề công dân chọn, tài khoản ACTIVE, địa chỉ hợp lệ).
- `security.session_revoked` (revoked_by_self = false, `revoked_by` khác chủ tài khoản): chủ tài khoản
  nhận trong ứng dụng, mẫu `officer_session_revoked` chủ đề `account_security` (không tắt được,
  db/notification V004), kèm người thực hiện và lý do đã che dữ liệu cá nhân (QT-SS8). Người thực hiện:
  có `revoked_by` thì "họ tên, đơn vị" tra qua `BatchGetOfficerNames`; không có, không tra được thì
  `actor.label` của envelope.
- `case.party_linked` (task T3.8, QT-C19): chỉ công dân vừa được gắn (`payload.citizen_id`) nhận trong
  ứng dụng, mẫu `case_party_linked` (chỉ kênh `in_app`), biến là mã hồ sơ, nhãn hình thức, nhãn vai;
  không tra các bên khác, không họ tên, số định danh. Chống trùng: event_id (Kafka) và `dedup_key`
  `case_party_linked:<case_party_id>:<citizen_id>` (một lần gắn một thông báo dù sự kiện phát lại).

- `privacy_request.due_soon`, `privacy_request.overdue` (topic `gddd.domain.privacy_request`, task T4.11,
  T4.17; QT-PR5, QT-PR6): cán bộ được giao (`assigned_officer_id`, nếu có) và lãnh đạo đơn vị (`unit_leader`,
  qua `ListOfficersForAssignment` theo `admin_unit_code` của yêu cầu; vắng hoặc null thì
  `ListCityWideOfficersByRole`) nhận trong ứng dụng, mẫu `privacy_request_due_soon`, `privacy_request_overdue`
  (chỉ `in_app`, biến là mã yêu cầu và hạn, đường dẫn `/admin/yeu-cau-du-lieu`). Chủ đề `privacy_request`
  (notification V005), không tắt được. `dedup_key` `<mẫu>:<request_id>:<officer_id>`. Không có ai nhận: ghi
  nhật ký lỗi và dead letter, không bỏ âm thầm (thời hạn 72 giờ là luật định).
- `periodic_report.overdue` (topic `gddd.domain.periodic_report`, task T4.17, QT-PP7): lãnh đạo đơn vị theo
  `admin_unit_code` của kỳ (kỳ cấp thành phố: toàn thành phố), mẫu `periodic_report_overdue` (chỉ `in_app`,
  biến `period_label`, `schedule_code`, `due_at`; không số liệu của kỳ; đường dẫn `/admin/bao-cao-dinh-ky`).
  Chủ đề `periodic_report`. `dedup_key` `periodic_report_overdue:<periodic_report_id>:<officer_id>`.

## Mẫu thông báo

Lưu ở `notification.notification_template` và `notification_template_version` (db/notification V003). `/admin/templates/**` chỉ phục vụ mẫu thông báo
(`kind` luôn `notification_template`, thân tạo không nhận `kind`); biểu mẫu hành chính ở
`/admin/document-templates/**` của document-service (QT-TP9, task T4.C1, đề xuất; CC-152 còn mở).
Phiên bản rời trạng thái nháp không sửa được nội dung (trigger `trg_ntv_content_frozen` và store không
có câu lệnh sửa). Quản lý qua `/api/v1/admin/templates/**` (docs/04 mục 3.19): `template.read`,
`template.draft` (tạo phần đầu mẫu `POST /admin/templates`, soạn, sửa với `If-Match`, xem thử),
`template.publish` (phát hành, thu hồi); người
phát hành khác người soạn (403 `PUBLISH_SELF_APPROVAL_FORBIDDEN`, `details`
`[{"field":"drafted_by","issue":"same_as_drafter"}]`, QT-TP2, task T4.C3). Phát hành và thu hồi ghi
`audit.entry_recorded` vào `notification.outbox_event` cùng giao dịch; job phát lên Kafka.
`placeholders` do service tách từ `title`, `body`, `short_body`; `sample_data` nhận giá trị JSON chuỗi,
số, đúng sai. Xem thử trả `channel`, `title`, `body` (sms, zalo dùng `short_body` nếu có); thiếu giá trị
cho placeholder trả 400 `VALIDATION_FAILED`, mỗi placeholder thiếu một phần tử `details`
(`sample_data.<placeholder>`, T2.C5). ContentTemplateVersion trả `version` (khoá lạc quan) cùng `version_no`. `drafted_by`, `published_by` là OfficerRef có `full_name`,
`unit_name` tra qua `BatchGetOfficerNames`; không tra được thì chỉ `id`. Lỗi ràng buộc CSDL ánh xạ
qua `libs/go/apperr/pgerr`.

**Nạp mẫu khởi tạo** (không qua migration vì `db/` thuộc contract-owner; giữ cùng tuyến
`POST /admin/templates` để dựng môi trường mới một lệnh):

```
notification-service -config cau-hinh.env -seed-templates -seed-drafted-by <officer.id người soạn>
```

Lệnh ghi đầu mục và **bản nháp v1** cho tám mẫu ở `internal/template/seed/` (ba mẫu v1 của T2.4,
`officer_session_revoked`, `case_party_linked` của T3.8, `privacy_request_due_soon`, `privacy_request_overdue`
của T4.11, `periodic_report_overdue` của T4.17), chỉ khi mẫu chưa có phiên bản nào; chạy lại không đổi nội dung
(đầu mục đã có thì giữ nguyên, kể cả `topic`: CSDL đã nạp trước T2.4c còn `officer_session_revoked` chủ đề
`case_state` phải sửa tay hoặc nạp lại). Ngoại lệ duy nhất: mẫu khởi tạo có `replaces_topic` (hai mẫu
`privacy_request_*`, T4.11 ghi tạm `case_state`) thì đầu mục đang mang đúng chủ đề tạm đó được đổi sang chủ đề
đúng (`privacy_request`, notification V005); không đụng phiên bản. Sau đó một lãnh
đạo khác người soạn phát hành từng bản nháp:
`POST /api/v1/admin/templates/{code}/drafts/{draft_id}/publish`. Chưa phát hành thì tác vụ dùng mẫu đó
vào dead letter.

**Giá trị riêng của bản triển khai** (task T4.29, M-22). Mẫu không viết cứng tên địa phương; bốn biến dưới đây
do service điền từ cấu hình lúc gửi và lúc xem thử, người soạn dùng như biến thường, tác vụ gửi không được mang
các biến này (mang thì lỗi biến, vào dead letter), `sample_data` mang thì bị thay bằng giá trị cấu hình:

| Biến trong mẫu | Lấy từ | Thiếu cấu hình thì hiện |
|---|---|---|
| `{{platform_name}}` | "Sàn giao dịch đất đai " + `GDDD_LOCALITY_NAME` | "Sàn giao dịch đất đai" |
| `{{platform_short_name}}` | "Sàn GDĐĐ " + `GDDD_LOCALITY_SHORT_NAME` (rỗng thì `GDDD_LOCALITY_NAME`) | "Sàn GDĐĐ" |
| `{{registry_office_name}}` | `GDDD_REGISTRY_OFFICE_NAME` | "Văn phòng Đăng ký đất đai" + `GDDD_LOCALITY_NAME` nếu có (như web, mobile) |
| `{{support_hotline}}` | `GDDD_SUPPORT_HOTLINE` | "tổng đài hỗ trợ của Văn phòng Đăng ký đất đai" |

Lệnh nạp không sửa mẫu đã có phiên bản, nên câu chữ mới của mẫu khởi tạo chỉ áp cho cụm nạp lần đầu. Cụm đã có
phiên bản cũ (câu chữ viết cứng) muốn đổi thì soạn bản nháp mới qua `/admin/templates` rồi phát hành như thường.

## Tin tức và thông báo chính thức (task T4.4)

Bảng `news_article`, `news_article_version`, `content_publication_log` (db/notification V001; docs/04
mục 3.24). Tuyến:

| Tuyến | Mã quyền | Việc |
|---|---|---|
| `GET /api/v1/admin/news` | `news.draft` | Mọi tin kể cả bản nháp, tin đã thu hồi; mỗi tin trả phiên bản mới nhất kèm `article_status`, `published_version_no` |
| `POST /api/v1/admin/news/drafts` | `news.draft` | Thân `NewsDraftWrite`: tin mới, hoặc bản nháp phiên bản mới của tin đã có (`article_id`) |
| `PATCH /api/v1/admin/news/drafts/{id}` | `news.draft` | Thân `NewsDraftWrite` (không `article_id`): sửa bản nháp đang mở của tin `{id}` (= `NewsItem.id`), `If-Match` là `version` của bản nháp |
| `POST /api/v1/admin/news/drafts/{id}/publish` | `news.publish` | Phát hành bản nháp đang mở |
| `POST /api/v1/admin/news/{id}/withdraw` | `news.publish` | Thu hồi, thân `NewsWithdrawRequest`: bắt buộc `reason`; `reason_code` có giá trị thì 400 tới khi chốt CC-224 |
| `GET /api/v1/news`, `GET /api/v1/news/{slug}` | không đăng nhập | Tin đang phát hành (`category`, `q`, `sort`, `meta.category_counts`); chi tiết kèm `version_history`, `version_no`; tin đã thu hồi vẫn mở được kèm người, lúc, lý do. `Cache-Control: public, max-age=300` |

- `NewsDraftWrite` (QT-NW9, T4.C0): `category`, `title`, `summary`, `body` bắt buộc ở cả POST và PATCH; `slug`
  tuỳ chọn (vắng thì dựng từ tiêu đề); `is_pinned` vắng thì giữ; `attachment_keys` vắng thì rỗng. Không có cờ
  phát hành trên endpoint soạn (QT-NW1): trường lạ trả 400. Ghim theo phiên bản (QT-NW13, notification V006,
  task T4.17; CẦN CHỐT T4.11-NEWS-PIN): `is_pinned` của thân bản nháp ghi vào `news_article_version.is_pinned`
  (vắng thì lấy của phiên bản trước), không đổi trang công khai; phát hành chép giá trị của phiên bản vào
  `news_article.is_pinned` trong cùng giao dịch; thu hồi đặt `false`. CSDL buộc quy tắc này (notification V007,
  `trg_na_pin_follows_version_*`, `trg_nav_pin_frozen`). Phản hồi `/admin/news**` mang hai trường (T4.C3):
  `is_pinned` là `news_article.is_pinned` (đang hiển thị công khai), `version_is_pinned` là
  `news_article_version.is_pinned` của phiên bản trả về (bản nháp: giá trị sẽ có hiệu lực khi phát hành).
- Phản hồi tạo, sửa, phát hành, thu hồi là `NewsItem`; ở `/admin/news**` có thêm `article_status`,
  `published_version_no`, `is_pinned`, `version_is_pinned`, `attachment_keys`.
- Dòng `audit_log` của phát hành, thu hồi dùng `category = config_change` (QT-NW12), mã `news.publish`,
  `news.withdraw`.
- Người phát hành không được là người soạn **hoặc người đã sửa** bản nháp (đọc từ các dòng
  `draft_created`, `draft_updated` của `content_publication_log`), kể cả khi có cả hai quyền: 403
  `PUBLISH_SELF_APPROVAL_FORBIDDEN` kèm `details` `[{"field":"drafted_by","issue":"same_as_drafter"}]` (QT-NW2,
  AC-006, task T4.C3). `chk_nav_no_self_publish` chặn thêm ở CSDL.
- Tin đã phát hành không sửa trực tiếp: tạo bản nháp phiên bản mới rồi phát hành (QT-NW4). Đường dẫn
  không đổi sau khi tạo; loại tin chỉ đổi được khi tin chưa từng phát hành.
- Phát hành, thu hồi ghi `content_publication_log` (cả người soạn và người phát hành) và
  `audit.entry_recorded` vào `outbox_event` trong cùng giao dịch; `audit_log_id` của dòng nhật ký
  phát hành là `aggregate_id` của sự kiện. blockchain-service gom lô Merkle và ghi mốc mọi bản ghi
  kiểm toán; không có nhánh nào bỏ qua.
- Thu hồi không xoá (QT-NW7). Vùng công khai không trả `drafted_by`, toàn văn chỉ ở chi tiết.
- `effective_from`, `issuing_unit_name`, `pdf_url` trả null; `effective_from` khác null ở yêu cầu phát
  hành trả 400 (CC-134). `body` là văn bản thuần tới khi chốt CC-134.
- Chưa có bước "gửi duyệt" (trạng thái chờ duyệt): enum `publishable_content_status` và OpenAPI chưa có
  (docs/07 A-21, `[CẦN CHỐT]` số 7). Phát hành bởi người khác người soạn là bước duyệt.

## HTTP

`/healthz`, `/readyz` (PostgreSQL, RabbitMQ, Redis). Hộp thư trong ứng dụng (docs/04 mục 3.19a):
`GET /api/v1/notifications`, `POST /api/v1/notifications/{id}/read` (realm công dân, tra
`ResolveCitizenBySubject` theo `vneid_subject_id`), `GET /api/v1/admin/notifications`,
`POST /api/v1/admin/notifications/{id}/read` (realm cán bộ, tra `GetOfficerAccessContextByExternalId`
theo `sub`, kiểm phiên theo `sid`). Phạm vi theo người nhận lọc ở câu truy vấn.

## Phân vùng

`notification.ensure_notification_partitions(GDDD_PARTITION_MONTHS_AHEAD)` chạy lúc khởi động (lỗi
thì không khởi động) và mỗi `GDDD_PARTITION_INTERVAL` (mặc định 24h); cảnh báo khi phân vùng DEFAULT có dòng.

## Lệnh

```
make build vet test fmt-check
make test-integration   # cần Docker
make lint               # golangci-lint bằng Docker
make docker
```
