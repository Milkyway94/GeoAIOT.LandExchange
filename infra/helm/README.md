# infra/helm — chart Helm của sàn (task T4.8)

Mỗi workload một chart, một phiên bản chart, một thẻ ảnh, một Application ArgoCD: mỗi service một đường phát hành
riêng (CLAUDE.md ràng buộc 11, docs/02 mục 6.3). Chart dùng chung cho mọi bản triển khai; giá trị riêng của bản triển
khai nằm ở `deployments/` (ADR-013, M-22). Cách tổ chức dưới đây là **đề xuất** của task T4.8 (docs/02 mục 6.3 ghi cách
dùng Helm, ArgoCD là đề xuất; Helm, ArgoCD, Harbor theo bản Technical Design).

## Cấu trúc

| Thư mục | Nội dung |
|---|---|
| `gddd-lib/` | Chart thư viện: Deployment, Service, ServiceAccount, ExternalSecret, PDB, HPA, tập tin cậy `/trust`, kiểm ràng buộc (`_guard.tpl`) |
| `charts/<chín service>/` | `identity-service`, `land-parcel-service`, `transaction-service`, `pricing-service`, `blockchain-service`, `notification-service`, `reporting-service`, `document-service`, `integration-gateway` |
| `charts/web/` | Hai bản phát hành: `citizen-web` (mặc định), `admin-web` (`values-admin.yaml`) |
| `charts/api-gateway/` | APISIX DB-less, hai bản phát hành: `api-gateway-public` (Service `gateway-public`), `api-gateway-internal` (`values-admin.yaml`, Service `gateway-admin`) |
| `charts/keycloak/` | Keycloak 26.4.7, realm dạng mã |
| `charts/geo-tile/` | pg_tileserv (Service `pg-tileserv`) |
| `charts/mock/` | Một giả lập `infra/mocks` mỗi bản phát hành (`mockName`); cấm ở prod |
| `charts/platform-bootstrap/` | Job: topic Kafka, định nghĩa RabbitMQ, bucket MinIO, CSDL ClickHouse |
| `charts/db-migrate/` | Job PreSync di chuyển lược đồ `db/` (xem "Giới hạn") |
| `charts/gddd-namespace/` | Bí danh tên logic (Service ExternalName) và NetworkPolicy theo vùng |
| `charts/dev-backing/` | Tầng dữ liệu một bản mỗi thành phần, chỉ dev (ảnh, phiên bản như `infra/compose`) |
| `charts/dev-secret-store/` | ClusterSecretStore giả (fake provider) chỉ dev, mọi giá trị tiền tố `dev-` |
| `deployments/<bản triển khai>/` | `values.yaml` + `<môi trường>/_global.yaml` + `<môi trường>/<bản phát hành>.yaml` |
| `kiem-tra.sh`, `kiem-tra-chart.py` | Nghiệm thu (chạy trong Docker, CI `.github/workflows/helm.yml`) |

Tệp của nguồn khác không chép mà đọc nguyên văn qua liên kết tượng trưng trong `files/` của chart:
`infra/gateway/apisix` (tuyến, plugin `gddd-edge`), `infra/keycloak/realms`, `infra/compose/kafka/topics.txt`,
`infra/compose/rabbitmq/definitions.json`. Helm in cảnh báo `found symbolic link in path`, là bình thường.

## Thứ tự giá trị

`values.yaml` của chart < tệp preset (`values-admin.yaml`) < `deployments/<bản>/values.yaml` <
`deployments/<bản>/<môi trường>/_global.yaml` < `deployments/<bản>/<môi trường>/<bản phát hành>.yaml`.
Tệp không có thì bỏ qua (ArgoCD `ignoreMissingValueFiles`). `global.*` trộn với mặc định ở `gddd-lib` (`_helpers.tpl`).

## Tên logic và bí danh

Mọi địa chỉ trong cụm dùng đúng tên host của `infra/compose` (`postgres`, `kafka`, `redis`, `identity-service:8081`,
`keycloak-edge`...), nên tuyến APISIX và `appsettings.json` không phải sửa. Ở dev, các tên đó là Service thật cùng
namespace. Ở staging, prod, chart `gddd-namespace` tạo Service ExternalName cùng tên trỏ tới Service thật ở namespace
khác hoặc của operator (`aliases` trong tệp giá trị của bản triển khai).

## Bí mật

Không chart nào chứa giá trị bí mật. Biến bí mật khai ở `secretEnv` (tên biến, khoá); `gddd-lib` dựng ExternalSecret
`<workload>-secrets` đọc kho `global.externalSecrets.storeName`, khoá ở kho `<keyPrefix>/<workload>`, thuộc tính là tên khoá
(hoặc dùng `existingSecret` do bên vận hành tạo). Chuỗi kết nối dựng từ mật khẩu bằng `$(BIẾN)` của Kubernetes
(mật khẩu phải an toàn trong URL và không chứa `;`). Ở dev, `dev-secret-store` cấp giá trị mẫu tiền tố `dev-` như
`.env.example`. Mỗi bản triển khai một kho, khoá riêng (docs/02 mục 6.4 bước 3): bản `trien-khai-mau` có giá trị mẫu khác
bản `can-tho`. Khoá ký Besu (`besu-signer-key`) cũng qua ExternalSecret, gắn tệp `/besu/signer.key`.
`ilis-mock` `webhook-token` và `integration-gateway` `ilis-webhook-token` phải cùng giá trị trong kho.

## Ràng buộc kiểm lúc dựng (`gddd-lib/templates/_guard.tpl`)

- Không khoá nào tắt ghi mốc (ràng buộc 6): từ chối mọi biến `GDDD_ANCHOR_DISABLE`, `GDDD_ANCHOR_ENABLED`,
  `GDDD_DISABLE_ANCHORING`, `GDDD_LEDGER_SKIP`, `GDDD_LEDGER_WRITE` hay tên chứa ANCHOR kèm DISABLE/SKIP ở mọi chart;
  `GDDD_LEDGER_PRIMARY_NETWORK` không được rỗng/`none`; `GDDD_ANCHOR_IMMEDIATE_TYPES` nếu khai phải đủ `case_approval`,
  `case_rejection`, `legal_data_change`, `restriction_add`, `privacy_request_decision`.
- Giả lập, `dev-backing`, `dev-secret-store`, `db-migrate seedDevData` không dựng được ngoài môi trường cho phép.
- Keycloak từ chối `proxyTrustedAddresses` rỗng; cụm gateway quản trị từ chối thiếu dải IP.

## Mạng Besu

Không nằm trong Kubernetes của sàn (ADR-005, `infra/besu/README.md`). `blockchain-service` chỉ gọi RPC ghi mốc của
validator 1: bật bằng `ledger.secondaryNetwork: besu` (hoặc primary theo lộ trình docs/11 mục 11.4a) và khai `besu.*`
trong tệp giá trị của bản triển khai. Khoá validator không bao giờ ở kho mã.

## Thêm một bản triển khai (docs/02 mục 6.4 bước 2)

1. Chép `deployments/trien-khai-mau/` thành `deployments/<bản mới>/`, đổi giá trị (tên miền, kho bí mật, `keyPrefix`,
   namespace, dải IP, địa chỉ đầu nối). Không sửa chart.
2. Thêm `infra/argocd/deployments/<bản mới>/<môi trường>.yaml` (cụm đích, namespace). Không sửa ApplicationSet.
3. Nạp bí mật riêng vào kho của bản mới. Chạy `bash infra/helm/kiem-tra.sh`.

## Nghiệm thu

```bash
bash infra/helm/kiem-tra.sh            # helm lint + template + kiểm bí mật + ca âm + kubeconform (Docker)
python3 infra/argocd/sinh-applicationset.py   # sinh lại ApplicationSet sau khi đổi danh sách bản phát hành
```

## Giới hạn hiện có

- **Web đọc URL lúc chạy** (T4.20): `TILE_URL`, `ADMIN_PORTAL_URL`, `OFFICER_OIDC_ISSUER`, `OFFICER_OIDC_CLIENT_ID`
  suy từ `global.domains`; `MAP_STYLE_URL`, `EXPLORER_BASE_URL` (chỉ `citizen-web`, lấy từ
  `runtimeConfig.explorerBaseUrl`, mặc định rỗng/ẩn liên kết Blockscout) là biến môi trường; một ảnh web dùng
  cho mọi bản triển khai (docs/02 mục 6.4).
- **Ảnh `gddd/db-migrate`** (T4.19, `infra/db-migrate/`; CẦN CHỐT: T4.8-MIGRATION-TOOL): CI chưa dựng và đẩy ảnh.
- **Tầng dữ liệu staging, prod**: operator ghim phiên bản ở `infra/argocd/bootstrap/data-operators.yaml`, tài nguyên cụm
  (CR) của PostgreSQL, Kafka, Elasticsearch chưa viết; RabbitMQ, Redis Sentinel, ClickHouse, MinIO chưa có chart
  (CẦN CHỐT: T4.8-DATA-TIER). Tên đích của bí danh là tên dự kiến.
- **Keycloak nhiều bản sao** cần cache phân tán, chưa cấu hình.
- NetworkPolicy chỉ giới hạn chiều vào; chiều ra qua proxy danh sách trắng tên miền (docs/02 mục 6.1) chưa có.

## CẦN CHỐT dùng trong chart

`T4.8-REGISTRY`, `T4.8-DOMAIN`, `T4.8-TLS`, `T4.8-INGRESS-CLASS`, `T4.8-REPLICAS`, `T4.8-RESOURCES`, `T4.8-SECRET-STORE`,
`T4.8-DATA-TIER`, `T4.8-DB-TLS`, `T4.8-KEYCLOAK-DB`, `T4.8-KC-PROXY-CIDR`, `T4.8-MIGRATION-TOOL`, `T4.8-TRUSTED-PROXY`,
`T4.8-STAGING-EXTERNAL`, `T4.8-GIT-REPO`, `T4.8-CLUSTER`, `T4.8-RELEASE-TAG`, `T4.8-ARGOCD`; và mã có sẵn: `GW-PLATFORM`,
`T1.9-ADMIN-CIDR`, `T2.1-OIDC-HOSTNAME`, `CC-04`, `CC-08`, `CC-12`, `CC-15`..`CC-18`, `CC-79`, `CC-91`, `CC-104`,
`CC-106`, `CC-150`, `CC-194`, `CC-214`, `D-06`, `EV-02`, `EV-04`, `T2.3-CHAIN-VERIFY-INTERVAL`, `T2.3-VC1-FLOOR`,
`T2.3-VC5-DELAY`, `T2.4-ZALO-API`, `T2.4-SMS-PROVIDER`, `T2.4-EMAIL-RELAY`, `T2.5-PRESIGN-HOST`, `T3.2-ORDER-EXPIRY`,
`T1.7-STALE-JOB`, `T1.7b-GRPC-DEADLINE-MARGIN`. Chỗ giữ dùng tên miền `.invalid` (RFC 2606) và dải địa chỉ tài liệu
RFC 5737 để hỏng an toàn (không phân giải, không tin nguồn nào) cho đến khi có giá trị thật.
