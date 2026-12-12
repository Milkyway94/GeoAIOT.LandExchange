// Package chain tính và kiểm mắt chuỗi của transaction_hash_chain (lớp 1 của sổ cái).
//
// Công thức đúng như trigger trg_thc_chain_link trong db/blockchain/migrations/V001__init.sql:
//
//	chain_hash = sha256(prev_chain_hash || record_hash || int8send(seq))
//
// int8send là 8 byte big-endian. Bản ghi đầu chuỗi có prev_chain_hash là 32 byte 0x00. Ứng dụng
// không đặt hai giá trị này khi ghi (trigger tính); gói này chỉ dùng để kiểm lại.
package chain

import (
	"bytes"
	"crypto/sha256"
	"encoding/binary"
	"fmt"
)

// Genesis là prev_chain_hash của bản ghi đầu chuỗi.
var Genesis = make([]byte, sha256.Size)

// Hash tính chain_hash.
func Hash(prev, recordHash []byte, seq int64) []byte {
	var s [8]byte
	binary.BigEndian.PutUint64(s[:], uint64(seq))
	h := sha256.New()
	h.Write(prev)
	h.Write(recordHash)
	h.Write(s[:])
	return h.Sum(nil)
}

// Link là một mắt chuỗi.
type Link struct {
	Seq           int64
	RecordHash    []byte
	PrevChainHash []byte
	ChainHash     []byte
}

// Break mô tả chỗ chuỗi vỡ.
type Break struct {
	Seq    int64
	Reason string
}

func (b Break) Error() string {
	return fmt.Sprintf("chuỗi băm vỡ tại seq %d: %s", b.Seq, b.Reason)
}

// Check kiểm một mắt so với chain_hash của mắt liền trước (nil nghĩa là mắt đầu chuỗi).
func Check(l Link, prevChainHash []byte) error {
	want := prevChainHash
	if want == nil {
		want = Genesis
	}
	if !bytes.Equal(l.PrevChainHash, want) {
		return Break{Seq: l.Seq, Reason: "prev_chain_hash không bằng chain_hash của mắt liền trước"}
	}
	if !bytes.Equal(l.ChainHash, Hash(l.PrevChainHash, l.RecordHash, l.Seq)) {
		return Break{Seq: l.Seq, Reason: "chain_hash không khớp prev_chain_hash, record_hash, seq"}
	}
	return nil
}
