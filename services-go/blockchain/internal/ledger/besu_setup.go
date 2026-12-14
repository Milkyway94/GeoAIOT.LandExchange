package ledger

import (
	"bytes"
	"context"
	"crypto/ecdsa"
	"errors"
	"fmt"
	"math/big"
	"os"
	"strings"
	"time"

	"github.com/ethereum/go-ethereum/accounts/abi/bind"
	"github.com/ethereum/go-ethereum/common"
	"github.com/ethereum/go-ethereum/crypto"

	"gddd-cantho/services-go/blockchain/internal/ledger/anchorregistry"
)

// LoadSignerKey đọc khoá riêng secp256k1 từ tệp (định dạng của Besu: 64 ký tự hex, có hoặc không
// có tiền tố 0x). Khoá chỉ đọc từ tệp gắn chỉ đọc (Kubernetes Secret, Vault Agent), không từ biến
// môi trường dạng chuỗi. Thông báo lỗi không bao giờ chứa nội dung tệp.
func LoadSignerKey(path string) (*ecdsa.PrivateKey, error) {
	raw, err := os.ReadFile(path) //nolint:gosec // đường tệp khoá là cấu hình của người vận hành
	if err != nil {
		return nil, fmt.Errorf("đọc tệp khoá ký %s: %w", path, err)
	}
	s := strings.TrimPrefix(strings.TrimSpace(string(raw)), "0x")
	key, err := crypto.HexToECDSA(s)
	clear(raw)
	if err != nil {
		return nil, fmt.Errorf("tệp khoá ký %s không phải khoá secp256k1 dạng hex", path)
	}
	return key, nil
}

// KeyFileTooOpen cho biết tệp khoá đọc được bởi nhóm hoặc người khác (để cảnh báo khi khởi động).
func KeyFileTooOpen(path string) bool {
	st, err := os.Stat(path)
	return err == nil && st.Mode().Perm()&0o077 != 0
}

// DeployResult là kết quả deploy hợp đồng ghi mốc.
type DeployResult struct {
	Contract common.Address
	TxHash   common.Hash
	Block    uint64
}

// DeployAnchorRegistry deploy AnchorRegistry bằng khoá quản trị (initialAdmin = địa chỉ của khoá
// đó) với initialWriter là tài khoản ký của blockchain-service, chờ biên nhận và kiểm mã đã deploy
// khớp bytecode runtime (runtime rỗng thì bỏ qua bước so). Dùng cho mạng thử và tiện ích deploy;
// deploy trên mạng thật là thao tác có ghi nhật ký kiểm toán (docs/02 mục 6.3).
func DeployAnchorRegistry(ctx context.Context, backend EVMBackend, chainID *big.Int, admin *ecdsa.PrivateKey,
	writer common.Address, runtime []byte, poll func()) (DeployResult, error) {
	if writer == (common.Address{}) {
		return DeployResult{}, errors.New("thiếu địa chỉ người ghi")
	}
	opts, err := bind.NewKeyedTransactorWithChainID(admin, chainID)
	if err != nil {
		return DeployResult{}, err
	}
	opts.Context = ctx
	adminAddr := crypto.PubkeyToAddress(admin.PublicKey)
	addr, tx, _, err := anchorregistry.DeployAnchorRegistry(opts, backend, adminAddr, writer)
	if err != nil {
		return DeployResult{}, fmt.Errorf("gửi giao dịch deploy: %w", err)
	}
	for {
		rcpt, err := backend.TransactionReceipt(ctx, tx.Hash())
		if err == nil && rcpt != nil {
			if rcpt.Status != 1 {
				return DeployResult{}, fmt.Errorf("giao dịch deploy %s bị revert", tx.Hash().Hex())
			}
			code, err := backend.CodeAt(ctx, addr, nil)
			if err != nil {
				return DeployResult{}, fmt.Errorf("đọc mã hợp đồng: %w", err)
			}
			if len(runtime) > 0 && !bytes.Equal(code, runtime) {
				return DeployResult{}, errors.New("mã hợp đồng trên chuỗi khác AnchorRegistry.bin-runtime")
			}
			return DeployResult{Contract: addr, TxHash: tx.Hash(), Block: rcpt.BlockNumber.Uint64()}, nil
		}
		if poll != nil {
			poll()
		}
		select {
		case <-ctx.Done():
			return DeployResult{}, fmt.Errorf("chờ biên nhận deploy %s: %w", tx.Hash().Hex(), ctx.Err())
		case <-time.After(200 * time.Millisecond):
		}
	}
}
