// Lệnh besu-deploy: deploy hợp đồng ghi mốc AnchorRegistry (task T5.1) lên mạng Besu, in địa chỉ hợp
// đồng để đặt vào GDDD_BESU_CONTRACT_ADDRESS của blockchain-service (task T5.3).
//
// Khoá quản trị (initialAdmin, CẦN CHỐT: CC-213) ký giao dịch deploy; người ghi (initialWriter) là tài
// khoản ký của blockchain-service, lấy theo địa chỉ hoặc suy từ tệp khoá. Khoá chỉ đọc từ tệp, không
// in ra. Dùng cho mạng thử; deploy trên mạng thật là thao tác có ghi nhật ký kiểm toán (docs/02 mục
// 6.3) và do người giữ khoá quản trị làm theo quy trình vận hành.
//
//	besu-deploy -rpc http://127.0.0.1:28545 -chain-id 92612 \
//	  -admin-key-file infra/besu/generated/keys/quan-tri/key \
//	  -writer-key-file infra/besu/generated/keys/ghi-moc/key \
//	  -runtime-bin contracts/solidity/abi/AnchorRegistry.bin-runtime
package main

import (
	"context"
	"encoding/hex"
	"errors"
	"flag"
	"fmt"
	"math/big"
	"os"
	"strings"
	"time"

	"github.com/ethereum/go-ethereum/common"
	"github.com/ethereum/go-ethereum/crypto"
	"github.com/ethereum/go-ethereum/ethclient"

	"gddd-cantho/services-go/blockchain/internal/ledger"
)

func main() {
	if err := run(); err != nil {
		fmt.Fprintln(os.Stderr, "besu-deploy:", err)
		os.Exit(1)
	}
}

func run() error {
	rpcURL := flag.String("rpc", "", "JSON-RPC HTTP của node Besu")
	chainID := flag.Uint64("chain-id", 0, "chain ID của mạng (CẦN CHỐT: BESU-CHAIN-ID)")
	adminKey := flag.String("admin-key-file", "", "tệp khoá quản trị hợp đồng (initialAdmin)")
	writerAddr := flag.String("writer", "", "địa chỉ người ghi (initialWriter)")
	writerKey := flag.String("writer-key-file", "", "tệp khoá người ghi; chỉ dùng để suy địa chỉ")
	runtimeBin := flag.String("runtime-bin", "", "AnchorRegistry.bin-runtime để kiểm mã đã deploy (tuỳ chọn)")
	timeout := flag.Duration("timeout", 2*time.Minute, "thời gian chờ biên nhận")
	flag.Parse()
	if *rpcURL == "" || *chainID == 0 || *adminKey == "" {
		return errors.New("cần -rpc, -chain-id, -admin-key-file")
	}
	writer, err := writerAddress(*writerAddr, *writerKey)
	if err != nil {
		return err
	}
	admin, err := ledger.LoadSignerKey(*adminKey)
	if err != nil {
		return err
	}
	var runtime []byte
	if *runtimeBin != "" {
		raw, err := os.ReadFile(*runtimeBin)
		if err != nil {
			return err
		}
		if runtime, err = hex.DecodeString(strings.TrimPrefix(strings.TrimSpace(string(raw)), "0x")); err != nil {
			return fmt.Errorf("%s không phải hex: %w", *runtimeBin, err)
		}
	}
	ctx, cancel := context.WithTimeout(context.Background(), *timeout)
	defer cancel()
	client, err := ethclient.DialContext(ctx, *rpcURL)
	if err != nil {
		return err
	}
	defer client.Close()
	id, err := client.ChainID(ctx)
	if err != nil {
		return fmt.Errorf("đọc chain id: %w", err)
	}
	want := new(big.Int).SetUint64(*chainID)
	if id.Cmp(want) != 0 {
		return fmt.Errorf("RPC trả chain id %s, tham số là %s", id, want)
	}
	res, err := ledger.DeployAnchorRegistry(ctx, client, want, admin, writer, runtime, nil)
	if err != nil {
		return err
	}
	fmt.Printf("GDDD_BESU_CONTRACT_ADDRESS=%s\n", res.Contract.Hex())
	fmt.Printf("# initialAdmin=%s initialWriter=%s tx=%s block=%d\n",
		crypto.PubkeyToAddress(admin.PublicKey).Hex(), writer.Hex(), res.TxHash.Hex(), res.Block)
	return nil
}

func writerAddress(addr, keyFile string) (common.Address, error) {
	switch {
	case addr != "" && keyFile != "":
		return common.Address{}, errors.New("chỉ dùng một trong -writer, -writer-key-file")
	case addr != "":
		if !common.IsHexAddress(addr) {
			return common.Address{}, fmt.Errorf("-writer không phải địa chỉ: %q", addr)
		}
		return common.HexToAddress(addr), nil
	case keyFile != "":
		k, err := ledger.LoadSignerKey(keyFile)
		if err != nil {
			return common.Address{}, err
		}
		return crypto.PubkeyToAddress(k.PublicKey), nil
	}
	return common.Address{}, errors.New("cần -writer hoặc -writer-key-file")
}
