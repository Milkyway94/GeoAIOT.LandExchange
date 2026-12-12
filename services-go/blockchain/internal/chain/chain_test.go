package chain

import (
	"crypto/sha256"
	"encoding/hex"
	"errors"
	"testing"
)

// Giá trị kỳ vọng tính độc lập: sha256(32 byte 0 || sha256("a") || 0x0000000000000001).
func TestHashMatchesTriggerFormula(t *testing.T) {
	rh := sha256.Sum256([]byte("a"))
	buf := append(append(append([]byte{}, Genesis...), rh[:]...), 0, 0, 0, 0, 0, 0, 0, 1)
	want := sha256.Sum256(buf)
	if hex.EncodeToString(Hash(Genesis, rh[:], 1)) != hex.EncodeToString(want[:]) {
		t.Fatal("công thức chain_hash phải khớp trigger trg_thc_chain_link")
	}
}

func TestCheck(t *testing.T) {
	rh := sha256.Sum256([]byte("a"))
	first := Link{Seq: 1, RecordHash: rh[:], PrevChainHash: Genesis, ChainHash: Hash(Genesis, rh[:], 1)}
	if err := Check(first, nil); err != nil {
		t.Fatal(err)
	}
	second := Link{Seq: 3, RecordHash: rh[:], PrevChainHash: first.ChainHash, ChainHash: Hash(first.ChainHash, rh[:], 3)}
	if err := Check(second, first.ChainHash); err != nil {
		t.Fatal(err)
	}
	var br Break
	if err := Check(second, Genesis); !errors.As(err, &br) || br.Seq != 3 {
		t.Fatal("mắt không nối vào mắt trước phải báo vỡ")
	}
	second.RecordHash = Genesis
	if err := Check(second, first.ChainHash); err == nil {
		t.Fatal("record_hash bị sửa phải báo vỡ")
	}
}
