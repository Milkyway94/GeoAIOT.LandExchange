package ledger

import (
	"encoding/hex"
	"errors"
	"strings"
	"sync"

	"github.com/ethereum/go-ethereum/accounts/abi"
	"github.com/ethereum/go-ethereum/rpc"

	"gddd-cantho/services-go/blockchain/internal/ledger/anchorregistry"
)

// revert là lỗi do hợp đồng từ chối (revert), giải mã theo các custom error trong ABI của
// AnchorRegistry. Name rỗng khi node báo revert mà không kèm dữ liệu giải mã được.
type revert struct {
	Name string
	Args []any
}

var (
	registryABIOnce sync.Once
	registryABI     *abi.ABI
)

func parsedABI() *abi.ABI {
	registryABIOnce.Do(func() {
		a, err := anchorregistry.AnchorRegistryMetaData.GetAbi()
		if err == nil {
			registryABI = a
		}
	})
	return registryABI
}

// decodeRevert nhận diện revert của hợp đồng trong lỗi JSON-RPC (eth_call, eth_estimateGas). Dữ
// liệu lỗi là bộ chọn 4 byte cộng tham số mã hoá ABI (go-ethereum và Besu cùng trả ở trường data).
func decodeRevert(err error) (revert, bool) {
	if err == nil {
		return revert{}, false
	}
	var de rpc.DataError
	if errors.As(err, &de) {
		if s, ok := de.ErrorData().(string); ok {
			if data, derr := hex.DecodeString(strings.TrimPrefix(s, "0x")); derr == nil && len(data) >= 4 {
				if r, ok := matchError(data); ok {
					return r, true
				}
				return revert{Name: "0x" + hex.EncodeToString(data[:4])}, true
			}
		}
	}
	msg := strings.ToLower(err.Error())
	if strings.Contains(msg, "execution reverted") || strings.Contains(msg, "revert") {
		return revert{Name: "execution reverted"}, true
	}
	return revert{}, false
}

func matchError(data []byte) (revert, bool) {
	a := parsedABI()
	if a == nil {
		return revert{}, false
	}
	for name, e := range a.Errors {
		if string(e.ID[:4]) != string(data[:4]) {
			continue
		}
		args, err := e.Inputs.Unpack(data[4:])
		if err != nil {
			return revert{Name: name}, true
		}
		return revert{Name: name, Args: args}, true
	}
	return revert{}, false
}
