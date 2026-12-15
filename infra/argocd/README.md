# infra/argocd — GitOps cho ba môi trường (task T4.8)

Đề xuất của task T4.8 theo docs/02 mục 6.3 ("mỗi môi trường một ApplicationSet"). Chart ở `infra/helm`.

| Tệp | Vai trò |
|---|---|
| `root.yaml` | Ứng dụng gốc (app-of-apps), áp tay một lần: đồng bộ `bootstrap/` |
| `bootstrap/project.yaml` | AppProject `gddd` (chỉ kho của sàn, chỉ namespace `gddd-*`), `gddd-platform` (operator) |
| `bootstrap/applicationset-{dev,staging,prod}.yaml` | Bản sinh từ `sinh-applicationset.py`, không sửa tay |
| `bootstrap/data-operators.yaml` | Operator tầng dữ liệu, chart ngoài ghim phiên bản (external-secrets 2.15.0, postgres-operator 2.0.3, strimzi-kafka-operator 1.4.0, eck-operator 3.6.0) |
| `deployments/<bản>/<môi trường>.yaml` | Bản triển khai bật ở môi trường đó: cụm đích, namespace theo vùng, nhánh |

ApplicationSet mỗi môi trường là ma trận (git generator trên `deployments/*/<môi trường>.yaml`) x (danh sách bản phát hành).
Application tên `<bản>-<môi trường>-<bản phát hành>`, mỗi service một Application (đường phát hành riêng).
Đồng bộ theo bậc `RollingSync` (nền -> khởi tạo -> ứng dụng): cần bật `applicationsets.enable-progressive-syncs`.
dev tự đồng bộ và tự xoá; staging tự đồng bộ, không tự xoá; prod đồng bộ thủ công.

| Môi trường | Namespace (docs/02 mục 6.1) | Có giả lập | Tầng dữ liệu |
|---|---|---|---|
| dev | `gddd-dev` | có | `dev-backing` |
| staging | `gddd-staging` | có (CẦN CHỐT: T4.8-STAGING-EXTERNAL) | operator |
| prod | `gddd-prod-public`, `gddd-prod-internal`, `gddd-prod-data` | không | operator |

Bản triển khai mẫu `trien-khai-mau` (M-22, dữ liệu giả lập) dùng namespace `gddd-mau-*`, khác bản `can-tho` chỉ ở giá trị.
Thêm bản triển khai: xem `infra/helm/README.md`. Kiểm: `bash infra/helm/kiem-tra.sh`.
