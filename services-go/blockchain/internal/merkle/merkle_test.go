package merkle

import (
	"bytes"
	"crypto/sha256"
	"fmt"
	"testing"
)

func leaves(n int) [][]byte {
	out := make([][]byte, n)
	for i := range out {
		h := sha256.Sum256([]byte(fmt.Sprintf("ban-ghi-%d", i)))
		out[i] = h[:]
	}
	return out
}

func TestSingleLeafRootIsRecordHash(t *testing.T) {
	l := leaves(1)
	r, err := Root(l)
	if err != nil || !bytes.Equal(r, l[0]) {
		t.Fatal("lô một bản ghi phải có gốc bằng record_hash")
	}
	p, _ := Proof(l, 0)
	if len(p) != 0 || !Verify(l[0], 0, 1, p, r) {
		t.Fatal("đường dẫn rỗng phải kiểm được")
	}
}

func TestProofsVerifyForAllSizes(t *testing.T) {
	for n := 1; n <= 33; n++ {
		l := leaves(n)
		r, err := Root(l)
		if err != nil {
			t.Fatal(err)
		}
		for i := 0; i < n; i++ {
			p, err := Proof(l, i)
			if err != nil {
				t.Fatal(err)
			}
			if !Verify(l[i], i, n, p, r) {
				t.Fatalf("n=%d i=%d: đường dẫn đúng không kiểm được", n, i)
			}
			if n > 1 && Verify(l[i], (i+1)%n, n, p, r) {
				t.Fatalf("n=%d i=%d: sai vị trí vẫn kiểm được", n, i)
			}
			bad := append([]byte(nil), l[i]...)
			bad[0] ^= 1
			if Verify(bad, i, n, p, r) {
				t.Fatalf("n=%d i=%d: lá bị sửa vẫn kiểm được", n, i)
			}
		}
	}
}

func TestKnownStructure(t *testing.T) {
	l := leaves(3)
	want := node(node(l[0], l[1]), l[2])
	got, _ := Root(l)
	if !bytes.Equal(got, want) {
		t.Fatal("cây 3 lá phải là H(H(a,b),c)")
	}
}

func TestErrors(t *testing.T) {
	if _, err := Root(nil); err == nil {
		t.Fatal("lô rỗng phải lỗi")
	}
	if _, err := Root([][]byte{{1, 2}}); err == nil {
		t.Fatal("lá sai độ dài phải lỗi")
	}
	if _, err := Proof(leaves(2), 5); err == nil {
		t.Fatal("chỉ số ngoài lô phải lỗi")
	}
	if Verify(leaves(1)[0], 0, 0, nil, nil) {
		t.Fatal("kích thước 0 không kiểm được")
	}
}
