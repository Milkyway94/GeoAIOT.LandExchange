package ledger

import (
	"context"
	"errors"
	"fmt"
	"time"
)

// ErrNotImplemented báo lớp sổ cái chưa có hiện thực. Không phải "bỏ qua ghi mốc": lô trên lớp đó
// nằm ở pending/failed và tiếp tục được thử lại, không bao giờ được coi là đã ghi.
var ErrNotImplemented = errors.New("lớp sổ cái chưa hiện thực")

// ErrIntegrity báo dữ liệu lô không khớp sổ cái (sự cố toàn vẹn, docs/09 mục 9.10). Không tự
// hoà giải, không tự ghi lại.
var ErrIntegrity = errors.New("sai lệch toàn vẹn sổ cái")

// ErrRejected báo hợp đồng ghi mốc từ chối giao dịch (revert) vì lý do khác sự cố toàn vẹn, ví dụ
// tài khoản ký chưa được cấp quyền ghi. Không thử lại ngay (docs/05 quy tắc besu_retry): lô chuyển
// failed và phát audit.anchor_failed để quản trị hệ thống xử lý; lô vẫn được kiểm lại theo giãn cách
// (chỉ đọc, ước lượng lại), không bao giờ bị bỏ (docs/09 mục 9.6).
var ErrRejected = errors.New("hợp đồng ghi mốc từ chối giao dịch")

// ErrNotConfigured báo lớp sổ cái có hiện thực nhưng service chưa được cấu hình đầu nối (RPC, hợp
// đồng, khoá ký). Lô trên lớp đó nằm chờ pending như khi lớp không khả dụng, không bao giờ được coi
// là đã ghi.
var ErrNotConfigured = errors.New("lớp sổ cái chưa được cấu hình đầu nối")

// Leaf là một bản ghi trong lô ghi mốc.
type Leaf struct {
	Seq        int64
	RecordType RecordType
	RecordID   string
	RecordHash []byte
}

// Batch là một lô ghi mốc trên một lớp (một dòng blockchain_anchor cùng các dòng
// anchor_record_link). Chỉ mang mã băm, không mang nội dung hồ sơ (QT-LG6).
type Batch struct {
	AnchorID   string
	GroupID    string
	Mode       Mode
	MerkleRoot []byte
	Leaves     []Leaf
	// TxHash, ChainID có khi lớp đã nhận giao dịch (để hỏi lại trạng thái).
	TxHash  *string
	ChainID *string
}

// Receipt là kết quả một lần gửi hoặc hỏi lại. TxHash, BlockNumber, ChainID chỉ có khi lớp thật
// sự trả về; không bao giờ đặt giá trị giả.
type Receipt struct {
	Status      Status // submitted hoặc confirmed
	TxHash      *string
	BlockNumber *int64
	ChainID     *string
	At          time.Time
}

// Health là trạng thái một lớp theo enum IntegrationStatus của OpenAPI
// (healthy, degraded, down, not_connected).
type Health string

// Bốn giá trị IntegrationStatus.
const (
	HealthHealthy      Health = "healthy"
	HealthDegraded     Health = "degraded"
	HealthDown         Health = "down"
	HealthNotConnected Health = "not_connected"
)

// Adapter là interface duy nhất cho việc ghi mốc và xác minh trên một lớp sổ cái. Ba hiện thực
// thay được cho nhau mà không sửa service khác (ADR-005).
type Adapter interface {
	// Network cho biết lớp của hiện thực.
	Network() Network
	// Submit gửi lô lên lớp sổ cái. Lỗi tạm thời thì trả lỗi thường (bản ghi nằm chờ, thử lại);
	// lỗi không thử lại được thì bọc ErrIntegrity hoặc ErrNotImplemented.
	Submit(ctx context.Context, b Batch) (Receipt, error)
	// Verify đối chiếu lô đã ghi với sổ cái: nil khi khớp, ErrIntegrity khi lệch.
	Verify(ctx context.Context, b Batch) error
	// Health trả trạng thái kết nối của lớp.
	Health(ctx context.Context) Health
}

// ValidatorReporter là phần tuỳ chọn của một Adapter lớp chuỗi khối: số validator đang ký khối, đọc qua
// RPC của mạng (LedgerLayerStatus.validators_online, task T2.3c, QT-AL7). Lớp không hiện thực interface
// này (lớp 1, NDAChain) trả validators_online = null; BesuAdapter hiện thực theo quy tắc
// besu_validators_online (task T5.5). Không bao giờ suy từ validator_count hay đặt giá trị giả. Lỗi đọc,
// chưa cấu hình RPC vận hành, mạng đứng đều là null.
type ValidatorReporter interface {
	ValidatorsOnline(ctx context.Context) (int, error)
}

// Registry giữ một hiện thực cho mỗi lớp.
type Registry struct {
	adapters map[Network]Adapter
}

// NewRegistry dựng Registry; bắt buộc đủ ba lớp để không lớp nào bị "lặng lẽ bỏ qua".
func NewRegistry(adapters ...Adapter) (*Registry, error) {
	r := &Registry{adapters: map[Network]Adapter{}}
	for _, a := range adapters {
		r.adapters[a.Network()] = a
	}
	for _, n := range Networks {
		if r.adapters[n] == nil {
			return nil, fmt.Errorf("thiếu hiện thực cho lớp %s", n)
		}
	}
	return r, nil
}

// For trả hiện thực của một lớp.
func (r *Registry) For(n Network) (Adapter, error) {
	a, ok := r.adapters[n]
	if !ok {
		return nil, fmt.Errorf("lớp sổ cái %q không có hiện thực", n)
	}
	return a, nil
}
