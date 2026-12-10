package config

import (
	"fmt"
	"slices"
)

// Environments là ba môi trường ở docs/02 mục 6.1.
var Environments = []string{"dev", "staging", "prod"}

// Base là phần cấu hình chung của mọi service Go. Service nhúng Base vào struct cấu hình
// riêng. Không có giá trị mặc định cho địa chỉ lắng nghe hay địa chỉ hạ tầng: tài liệu chưa
// quy định, nên khai báo thiếu là lỗi lúc khởi động thay vì đoán.
type Base struct {
	ServiceName string `env:"GDDD_SERVICE_NAME" required:"true"`
	Environment string `env:"GDDD_ENV" required:"true"`
	LogLevel    string `env:"GDDD_LOG_LEVEL" default:"info"`
	// OTLPEndpoint rỗng thì không xuất trace và metric (vẫn lan truyền traceparent).
	OTLPEndpoint string `env:"GDDD_OTLP_ENDPOINT"`
	OTLPInsecure bool   `env:"GDDD_OTLP_INSECURE" default:"false"`
}

// Validate kiểm giá trị môi trường.
func (b Base) Validate() error {
	if !slices.Contains(Environments, b.Environment) {
		return fmt.Errorf("GDDD_ENV = %q, chỉ nhận %v", b.Environment, Environments)
	}
	return nil
}

// IsDev cho biết đang ở môi trường phát triển.
func (b Base) IsDev() bool { return b.Environment == "dev" }
