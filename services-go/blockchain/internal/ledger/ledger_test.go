package ledger

import (
	"context"
	"crypto/sha256"
	"errors"
	"slices"
	"testing"

	"gddd-cantho/services-go/blockchain/internal/chain"
	"gddd-cantho/services-go/blockchain/internal/merkle"
)

func ptr(n Network) *Network { return &n }

func TestLayers(t *testing.T) {
	cases := []struct {
		name      string
		primary   Network
		secondary *Network
		want      []Layer
		wantErr   bool
	}{
		{"pha 1", NetworkLocalHashChain, nil, []Layer{{NetworkLocalHashChain, RolePrimary}}, false},
		{"pha 2a ghi kép", NetworkLocalHashChain, ptr(NetworkBesu),
			[]Layer{{NetworkLocalHashChain, RolePrimary}, {NetworkBesu, RoleSecondary}}, false},
		{"pha 2b: lớp 1 thành archive, vẫn ghi", NetworkBesu, nil,
			[]Layer{{NetworkBesu, RolePrimary}, {NetworkLocalHashChain, RoleArchive}}, false},
		{"trùng primary", NetworkBesu, ptr(NetworkBesu), nil, true},
		{"giá trị lạ", Network("ethereum"), nil, nil, true},
	}
	for _, c := range cases {
		t.Run(c.name, func(t *testing.T) {
			got, err := Layers(c.primary, c.secondary)
			if (err != nil) != c.wantErr {
				t.Fatalf("lỗi %v", err)
			}
			if c.wantErr {
				return
			}
			if len(got) != len(c.want) {
				t.Fatalf("được %v", got)
			}
			primaries := 0
			for i := range got {
				if got[i] != c.want[i] {
					t.Fatalf("được %v", got)
				}
				if got[i].Role == RolePrimary {
					primaries++
				}
			}
			if primaries != 1 {
				t.Fatal("phải đúng một lớp primary")
			}
		})
	}
}

func TestEnumsMatchSchema(t *testing.T) {
	if len(Networks) != 3 || len(RecordTypes) != 13 {
		t.Fatal("anchor_network có 3 giá trị, ledger_record_type có 13 giá trị (V008)")
	}
	if _, err := ParseRecordType("privacy_request_decision"); err != nil {
		t.Fatalf("privacy_request_decision (blockchain V006) phải hợp lệ: %v", err)
	}
	if !slices.Contains(MandatoryImmediate, RecordPrivacyRequestDecision) {
		t.Fatal("privacy_request_decision thuộc tập bắt buộc tức thời (docs/09 mục 9.6, transaction V011)")
	}
	if _, err := ParseRecordType("retention_legal_hold"); err != nil || slices.Contains(MandatoryImmediate, RecordRetentionLegalHold) {
		t.Fatalf("retention_legal_hold (blockchain V007) hợp lệ và ghi theo lô: %v", err)
	}
	for _, rt := range []RecordType{RecordSettingChange, RecordComplaintResponse} {
		if _, err := ParseRecordType(string(rt)); err != nil || slices.Contains(MandatoryImmediate, rt) {
			t.Fatalf("%s (blockchain V008) hợp lệ và ghi theo lô: %v", rt, err)
		}
	}
	if _, err := ParseMode("skip"); err == nil {
		t.Fatal("không có anchor_mode nào nghĩa là bỏ qua")
	}
}

func TestEVMAdaptersWithoutConnectorWait(t *testing.T) {
	for _, tc := range []struct {
		a    Adapter
		want error
	}{{&BesuAdapter{}, ErrNotConfigured}, {NDAChainAdapter{}, ErrNotImplemented}} {
		a := tc.a
		if _, err := a.Submit(context.Background(), Batch{}); !errors.Is(err, tc.want) {
			t.Fatalf("%s: muốn %v", a.Network(), tc.want)
		}
		if err := a.Verify(context.Background(), Batch{}); !errors.Is(err, tc.want) {
			t.Fatalf("%s: muốn %v", a.Network(), tc.want)
		}
		if a.Health(context.Background()) != HealthNotConnected {
			t.Fatal("chưa kết nối")
		}
	}
}

func TestRegistryNeedsAllThreeLayers(t *testing.T) {
	if _, err := NewRegistry(&BesuAdapter{}, NDAChainAdapter{}); err == nil {
		t.Fatal("thiếu lớp 1 phải lỗi")
	}
}

type fakeChain struct {
	links map[int64]chain.Link
	prev  map[int64][]byte
}

func (f fakeChain) LinksWithPrev(context.Context, []int64) (map[int64]chain.Link, map[int64][]byte, error) {
	return f.links, f.prev, nil
}
func (f fakeChain) Ping(context.Context) error { return nil }

func buildChain(n int) (fakeChain, []Leaf) {
	fc := fakeChain{links: map[int64]chain.Link{}, prev: map[int64][]byte{}}
	var leaves []Leaf
	var prev []byte
	for i := 1; i <= n; i++ {
		h := sha256.Sum256([]byte{byte(i)})
		p := prev
		if p == nil {
			p = chain.Genesis
		}
		l := chain.Link{Seq: int64(i), RecordHash: h[:], PrevChainHash: p, ChainHash: chain.Hash(p, h[:], int64(i))}
		fc.links[l.Seq], fc.prev[l.Seq] = l, prev
		prev = l.ChainHash
		leaves = append(leaves, Leaf{Seq: l.Seq, RecordType: RecordCaseApproval, RecordID: "x", RecordHash: h[:]})
	}
	return fc, leaves
}

func TestLocalHashStore(t *testing.T) {
	fc, leaves := buildChain(5)
	hashes := make([][]byte, len(leaves))
	for i, l := range leaves {
		hashes[i] = l.RecordHash
	}
	root, _ := merkle.Root(hashes)
	s := LocalHashStore{Chain: fc}
	rc, err := s.Submit(context.Background(), Batch{AnchorID: "a", MerkleRoot: root, Leaves: leaves})
	if err != nil || rc.Status != StatusConfirmed || rc.TxHash != nil || rc.BlockNumber != nil || rc.ChainID != nil {
		t.Fatalf("lớp 1 xác nhận, không có tx_hash, số khối, chain id: %+v %v", rc, err)
	}
	// Sửa một mắt giữa chuỗi.
	l := fc.links[3]
	l.RecordHash = append([]byte(nil), l.RecordHash...)
	l.RecordHash[0] ^= 1
	fc.links[3] = l
	if err := s.Verify(context.Background(), Batch{MerkleRoot: root, Leaves: leaves}); !errors.Is(err, ErrIntegrity) {
		t.Fatalf("mắt bị sửa phải ra ErrIntegrity, được %v", err)
	}
	bad := append([]byte(nil), root...)
	bad[0] ^= 1
	if err := s.Verify(context.Background(), Batch{MerkleRoot: bad, Leaves: leaves}); !errors.Is(err, ErrIntegrity) {
		t.Fatal("gốc sai phải ra ErrIntegrity")
	}
}
