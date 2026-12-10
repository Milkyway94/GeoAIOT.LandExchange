# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

# Sàn giao dịch đất đai TP Cần Thơ — hướng dẫn cho Claude Code

Đây là bộ tài liệu thiết kế hệ thống. **Chưa có mã nguồn.** Nhiệm vụ của bạn là đọc tài
liệu rồi sinh mã theo kế hoạch ở `docs/13-ke-hoach-thuc-thi.md`, hoặc trả lời câu hỏi về
hệ thống dựa trên tài liệu.

Hệ thống là nền tảng giao dịch quyền sử dụng đất **do nhà nước vận hành**, chủ quản là Sở
Nông nghiệp và Môi trường TP Cần Thơ, nghiệp vụ trực tiếp do Văn phòng Đăng ký đất đai và
28 chi nhánh thực hiện. Không phải sàn môi giới thương mại.

## Trước khi viết mã: kế hoạch thực thi và stack

**Việc xây dựng chạy theo `docs/13-ke-hoach-thuc-thi.md`**: Mốc 0 đến Mốc 4 cộng nhánh
sổ cái Besu, mỗi mốc chia đợt, mỗi task giao cho một subagent định nghĩa trong
`.claude/agents/`. Phiên chính là điều phối viên: giao task, kiểm báo cáo, gọi `verifier`,
hợp nhất. Đọc mục 13.1–13.4 trước khi giao bất kỳ task nào.

**Stack chuẩn là bản "Thiết kế Kiến trúc & Technical Design" của chủ đầu tư** (chốt
10/12/2026): service nghiệp vụ .NET 10, service hạ tầng Go, gọi nội bộ bằng gRPC,
Elasticsearch 8, Keycloak tự host cho cán bộ, công dân chỉ VNeID. Bảng đầy đủ ở
`docs/13` mục 13.3 (chương 02, 10 và `README.md` đã đổi theo ở task T0.1). Gặp chỗ hai bên
nói khác thì theo `docs/13`.

Luật chạy song song (`docs/13` mục 13.4), tóm tắt những điều hay vi phạm:
- `contracts/`, `db/`, `specs/`, `docs/` chỉ subagent `contract-owner` được sửa. Subagent
  khác thấy hợp đồng sai thì ghi vào mục "Cần sửa hợp đồng" trong báo cáo, không tự sửa.
- Mỗi task một worktree, nhánh `m<mốc>/<mã task>`, gọi Agent với `isolation: "worktree"`.
  Hợp nhất thử vào nhánh mốc `moc-<n>` (không đặt tên `m<n>` vì trùng tiền tố nhánh task);
  chỉ hợp nhất nhánh mốc vào `main` khi `verifier` báo đạt. Worktree mới có thể tách từ
  `main` thay vì nhánh mốc — lời giao việc phải bảo subagent kiểm `git log` và
  `git reset --hard moc-<n>` nếu thiếu commit cần thiết.
- Mọi lời gọi hệ thống ngoài (iLIS, VNeID, Kho bạc, Thuế, CA, TSA...) đi qua giả lập trong
  `infra/mocks/`. Gặp `[CẦN CHỐT]` thì dùng mặc định trong tài liệu nếu có và đánh dấu
  `// CẦN CHỐT: <mã>` trong code.

## Lệnh kiểm tra hiện có

Chưa có build hay test của mã nguồn. Kiểm hợp đồng (mọi lệnh thoát 0 khi sạch, chạy lại
sau mỗi lượt sửa `docs/`, `db/`, `specs/`, `contracts/`):

```bash
python3 -I kiem-tra-ten.py                    # tên bảng, cột, enum trong các chương khớp schema.sql
python3 -I kiem-tra-doi-chieu.py              # bảng/enum ch.03, mã quyền ch.06–07, đường dẫn API ch.07
python3 -I contracts/events/kiem-tra-su-kien.py   # schema sự kiện khớp ch.04 mục 4.2 và catalog
python3 -I contracts/proto/kiem-tra-enum.py   # enum .proto khớp 1-1 enum Postgres trong db/
docker run --rm -v "$PWD/contracts/proto:/workspace" -w /workspace bufbuild/buf lint
docker run --rm -v "$PWD:/w" -w /w python:3.12-slim sh -c \
  "pip install -q openapi-spec-validator pyyaml && python -I contracts/openapi/kiem-tra-openapi.py"
```

Sau khi sửa nguồn chuẩn, sinh lại bản gộp: `bash db/gop-schema.sh` (→ `specs/schema.sql`) và
`python3 contracts/openapi/gop-openapi.py` (→ `specs/openapi.yaml`). Không sửa tay hai bản gộp.

Nạp lược đồ và chạy kiểm thử ràng buộc trên PostgreSQL 16 + PostGIS thật (máy không có
`psql`, dùng Docker); mọi thay đổi `db/` phải nạp thật lên CSDL trống, phân tích cú pháp không đủ:

```bash
docker run -d --name sandat-pg -e POSTGRES_PASSWORD=dev -e POSTGRES_DB=sandat postgis/postgis:16-3.4
PSQL="docker exec -i sandat-pg psql -U postgres -d sandat" bash db/nap-thu.sh
docker exec -i sandat-pg psql -X -U postgres -d sandat < specs/kiem-thu-rang-buoc.sql
docker rm -f sandat-pg
```

Không có PostGIS thì dùng `specs/postgis-shim-kiem-thu.sql` theo `specs/kiem-thu-rang-buoc.md`
(lớp giả, không kiểm được phần không gian).

Tám điểm bản Technical Design và bộ tài liệu này còn khác nhau (vai trò, máy trạng thái,
tách CSDL, thư viện Besu, Python ở pricing, chu kỳ Merkle, số liệu số hoá, Keycloak với
VNeID) liệt kê ở `docs/13` mục 13.2. Không tự chọn; hỏi người dùng.

## Đọc gì trước

Luôn đọc `docs/00-tong-quan.md` trước tiên. Sau đó đọc đúng chương cần cho việc đang làm:

| Việc bạn đang làm | Đọc |
|---|---|
| Hiểu bối cảnh, pháp lý, thuật ngữ | `docs/00-tong-quan.md` |
| Sinh logic nghiệp vụ, máy trạng thái, kiểm điều kiện | `docs/01-nghiep-vu.md` |
| Dựng service, chọn thư viện, cấu trúc thư mục | `docs/02-kien-truc.md` |
| Viết migration, entity, repository | `docs/03-mo-hinh-du-lieu.md` + `db/<schema>/migrations/` (nguồn chuẩn; `specs/schema.sql` là bản gộp sinh tự động) |
| Viết controller, DTO, client | `docs/04-api.md` + `contracts/openapi/` (nguồn chuẩn; `specs/openapi.yaml` là bản gộp sinh tự động) |
| Viết đầu nối hệ thống ngoài | `docs/05-tich-hop.md` |
| Viết guard, policy, kiểm quyền | `docs/06-phan-quyen.md` |
| Dựng màn hình, route, thành phần giao diện | `docs/07-man-hinh.md` + `docs/08-design-system.md` |
| Viết nhật ký, ký số, mã hoá, ghi mốc sổ cái | `docs/09-bao-mat.md` |
| Dựng mạng Besu, vận hành node, lộ trình sổ cái | `docs/11-ke-hoach.md` mục 11.4a và M-23 |
| Cấu hình hạ tầng, giám sát, sao lưu | `docs/10-phi-chuc-nang.md` |
| Chia việc, quyết định làm gì trước | `docs/11-ke-hoach.md` |
| Giao task cho subagent, chạy song song theo mốc | `docs/13-ke-hoach-thuc-thi.md` + `.claude/agents/` |

Thiết kế giao diện gốc nằm trong `design/` dưới dạng 58 artboard HTML (`*.dc.html`). Khi dựng màn hình,
**đọc file artboard tương ứng** thay vì tự nghĩ bố cục — các trường và trạng thái trên đó
đã được khách chốt.

## Ràng buộc không được vi phạm

Đây là những điều đã chốt với khách và có căn cứ pháp lý. Nếu một yêu cầu mới xung đột với
chúng, **dừng lại và hỏi**, đừng tự sửa tài liệu theo yêu cầu.

1. **Không có cấp huyện.** Từ 01/7/2025 theo Nghị quyết 1668/NQ-UBTVQH15, Cần Thơ hợp nhất
   với Hậu Giang và Sóc Trăng, bỏ cấp huyện, còn 103 đơn vị cấp xã (31 phường, 72 xã).
   Ninh Kiều, Cái Răng, Ô Môn, Thốt Nốt... là **phường**, không phải quận. Không sinh code,
   dữ liệu mẫu hay giao diện nào có khái niệm `district`.
2. **Danh mục hành chính phải có phiên bản.** Giấy chứng nhận cấp trước 01/7/2025 ghi địa chỉ
   cũ, hệ thống phải tra ra được. Không bao giờ sửa trực tiếp bản ghi đơn vị hành chính.
3. **VNPT iLIS là nguồn dữ liệu gốc** về hồ sơ địa chính. Sàn không ghi đè iLIS. Khi dữ liệu
   lệch, tạm khoá giao dịch thửa đất và đẩy vào hàng đợi chờ cán bộ, không tự hoà giải.
4. **VNeID là cách đăng nhập duy nhất của công dân.** Không sinh đăng ký email/mật khẩu,
   không sinh luồng KYC riêng, không sinh OTP SMS làm yếu tố chính.
5. **Sàn không phải một bên trong hợp đồng.** Không bảo lãnh giao dịch, không phán quyết
   tranh chấp. Tiền cọc tranh chấp giữ nguyên tại Kho bạc đến khi hai bên thoả thuận hoặc
   có phán quyết của toà. Không sinh chức năng nào hàm ý sàn xử tranh chấp.
6. **Mọi quyết định hành chính phải vào nhật ký kiểm toán** kèm người quyết định, và phải
   ghi mốc lên sổ cái. Sổ cái là **ba lớp trong một lộ trình**, không phải ba phương án để
   chọn một: lớp một là chuỗi băm nội bộ trong PostgreSQL (`transaction_hash_chain`, mỗi bản
   ghi chứa hash bản ghi trước) cộng ký số PKI và dấu thời gian TSA theo RFC 3161; lớp hai là
   **mạng Hyperledger Besu riêng cấp thành phố** (bốn validator cộng một boot node, đồng thuận
   IBFT 2.0); lớp ba là NDAChain ở Pha 3 trở đi. Blockchain Service đặt sau pattern
   **Adapter/Strategy**: một interface, phần hiện thực thay được giữa ba lớp mà không sửa
   service nào khác. **Không được tắt** việc ghi mốc đối với thao tác duyệt, từ chối và sửa dữ
   liệu pháp lý: không sinh cờ cấu hình, biến môi trường hay nhánh mã nào bỏ qua được bước này.
   Sổ cái không khả dụng thì bản ghi nằm chờ trong hàng đợi, nghiệp vụ vẫn chạy, giao diện
   hiển thị "đang chờ ghi mốc" và **không bao giờ hiển thị mã giả**. Lộ trình đầy đủ ở
   `docs/11-ke-hoach.md` mục 11.4a.
7. **Từ chối hồ sơ phải chọn lý do theo mẫu** kèm căn cứ pháp lý. Không cho nhập lý do tự do.
8. **Giấy tờ nhân thân lấy từ VNeID**, công dân không phải nộp. Không sinh ô tải lên cho
   chứng minh nhân dân, căn cước, hộ khẩu.
9. **Quản trị hệ thống không được xem nội dung hồ sơ nghiệp vụ.** Tách quyền này ở tầng
   truy vấn, không chỉ ẩn trên giao diện.
10. **Phạm vi dữ liệu theo đơn vị hành chính** phải thực thi ở tầng truy vấn. Cán bộ cấp xã
    chỉ thấy hồ sơ thuộc xã mình.
11. **Kiến trúc là microservices gồm chín service theo bản chốt của chủ đầu tư**, không phải
    modular monolith: `identity-service`, `land-parcel-service`, `transaction-service`,
    `pricing-service`, `blockchain-service`, `notification-service`, `reporting-service`,
    `document-service`, `integration-gateway`. Mọi lời gọi từ ngoài vào đi qua API Gateway
    (Kong hoặc Apache APISIX). Mỗi service có đường phát hành riêng. Không gộp chín service
    thành một khối vì "giai đoạn 1 chưa cần tách", và không tự thêm service thứ mười mà không
    hỏi. Ranh giới dữ liệu giữa các service xem `docs/02-kien-truc.md` và `docs/11-ke-hoach.md`
    mục 11.0.
12. **Phân biệt rõ quyết định của chủ đầu tư với đề xuất của tài liệu.** Khi sửa hoặc viết tài
    liệu: mục nào là quyết định của chủ đầu tư thì ghi rõ "theo bản chốt" kèm mục tương ứng;
    mục nào là đề xuất của tài liệu thì ghi rõ là đề xuất, và chỗ cần quyết thì đánh
    `[CẦN CHỐT]` kèm câu hỏi và người trả lời. **Không đặt tên mục là "chốt" cho một đề xuất.**
    Khi hai bên nói khác nhau thì bản chốt thắng. Không được tự loại một quyết định của chủ
    đầu tư bằng lập luận kỹ thuật của chính mình — nếu thấy quyết định đó có vấn đề thì viết
    thành một mục trong `docs/12-viec-can-chot.md` để chủ đầu tư quyết lại, rồi dừng và hỏi.
    Đây là lỗi đã mắc một lần với quyết định về sổ cái (xem `docs/12-viec-can-chot.md` mục
    `P5-03` và `P5-20`), không được lặp.

## Quy ước mã nguồn

- **Định danh trong code bằng tiếng Anh snake_case** (bảng, trường, enum) hoặc camelCase
  (biến, hàm, theo chuẩn của ngôn ngữ). **Chuỗi hiển thị bằng tiếng Việt có dấu.**
- Không trộn hai ngôn ngữ trong một định danh. `land_parcel` đúng, `thua_dat` sai,
  `landThuaDat` sai.
- Tên enum và giá trị enum lấy đúng từ `db/<schema>/migrations/` và `docs/03-mo-hinh-du-lieu.md`
  — **hai nguồn này là nguồn chuẩn cho mọi enum** (từ task T0.7). `specs/schema.sql` là bản gộp
  sinh bằng `db/gop-schema.sh`, đọc được nhưng không sửa tay. Nếu một chương khác dùng tên khác,
  chương đó sai, không phải schema. Nếu cần giá trị mới, thêm vào `db/` và chương 03 trước, sinh
  lại bản gộp, rồi mới dùng.
- Đặc tả API: nguồn chuẩn là `contracts/openapi/` (một tệp mỗi service cùng `common.yaml`);
  `specs/openapi.yaml` là bản gộp sinh bằng `contracts/openapi/gop-openapi.py`, không sửa tay.
- Phân biệt `rejected` (từ chối về nội dung, công dân có quyền khiếu nại 30 ngày) với
  `returned` (trả lại vì quá hạn bổ sung, công dân nộp lại hồ sơ mới). Đừng dùng lẫn: hai
  trạng thái này kéo theo nghĩa vụ hành chính khác nhau.
- Mọi mốc thời gian lưu kèm múi giờ. Giờ hiển thị là `Asia/Ho_Chi_Minh`.
- Tiền lưu bằng số nguyên đơn vị đồng, không dùng số thực.
- Diện tích lưu bằng mét vuông, hai chữ số thập phân.
- Dữ liệu không gian dùng PostGIS, hệ quy chiếu `[CẦN CHỐT: VN-2000 múi 3 độ hay EPSG:4326]`.

## Khi bạn thiếu thông tin

Tài liệu có nhiều chỗ đánh dấu `[CẦN CHỐT]` kèm câu hỏi và người cần trả lời. Đó là những
chỗ **chưa có câu trả lời thật**, không phải chỗ để bạn đoán.

Khi gặp `[CẦN CHỐT]` trên đường làm việc:
- Nếu vẫn làm được bằng cách tham số hoá, hãy làm vậy và để giá trị trong file cấu hình.
- Nếu không, dừng và nêu rõ cần ai quyết cái gì.
- Không thay `[CẦN CHỐT]` bằng một con số bạn tự nghĩ ra.

Tương tự, **không bịa số liệu nghiệp vụ** (số thửa đất, số hồ sơ, doanh thu) vào dữ liệu
mẫu hay giao diện demo mà không ghi rõ là dữ liệu giả lập.

## Văn phong tài liệu và giao diện

Phong cách đã chốt là "Modern Civic Digital Platform": chính thống, mật độ thông tin hợp lý,
màu tiết chế. `docs/08-design-system.md` có checklist Anti AI Slop — đó là **tiêu chí nghiệm
thu**, không phải gợi ý. Tóm lại những điều cấm: gradient tím-xanh, glassmorphism, neon, bo
góc viên thuốc, emoji thay icon, mọi thứ thành card, hero toàn màn hình, câu marketing sáo
rỗng, số liệu giả, nút không có nghiệp vụ, tự thêm chatbot.

Trong tài liệu và chuỗi hiển thị, dùng thuật ngữ nhất quán: "thửa đất" không "lô đất",
"hồ sơ" không "đơn", "cán bộ" không "nhân viên", "công dân" không "người dùng" khi nói về
bên dân, "tin rao bán" không "listing", "phường, xã" không "quận, huyện".
