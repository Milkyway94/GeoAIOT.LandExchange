// Package merkle dựng cây Merkle của một lô ghi mốc, sinh và kiểm đường dẫn Merkle.
//
// Định dạng cây (đề xuất của task T2.3; tài liệu chưa quy định, xem báo cáo "Cần sửa hợp đồng"):
//
//   - Lá là record_hash của bản ghi (32 byte, SHA-256 của bản tuần tự hoá chuẩn), giữ nguyên,
//     không băm lại. Nhờ vậy lô một bản ghi có merkle_root bằng đúng record_hash (docs/03 mục 10.2:
//     "Với immediate là băm của một bản ghi").
//   - Nút trong là SHA-256(0x01 || trái || phải).
//   - Chia cây theo RFC 9162 mục 2.1.1: với n > 1 lá, k là luỹ thừa 2 lớn nhất nhỏ hơn n, cây trái
//     là k lá đầu, cây phải là phần còn lại. Không nhân đôi lá cuối (tránh lỗi kiểu CVE-2012-2459).
//   - Thứ tự lá là thứ tự seq trong transaction_hash_chain.
//   - Đường dẫn là danh sách mã băm anh em từ lá lên gốc (RFC 9162 mục 2.1.3.1). Kiểm được khi biết
//     leaf_index, kích thước lô (event_count) và merkle_root, theo RFC 9162 mục 2.1.3.2.
package merkle

import (
	"bytes"
	"crypto/sha256"
	"errors"
)

// HashSize là độ dài mã băm.
const HashSize = sha256.Size

const nodePrefix = 0x01

// ErrEmpty báo lô rỗng.
var ErrEmpty = errors.New("merkle: lô rỗng")

func node(l, r []byte) []byte {
	h := sha256.New()
	h.Write([]byte{nodePrefix})
	h.Write(l)
	h.Write(r)
	return h.Sum(nil)
}

func split(n int) int {
	k := 1
	for k<<1 < n {
		k <<= 1
	}
	return k
}

// Root tính gốc cây của các lá.
func Root(leaves [][]byte) ([]byte, error) {
	if len(leaves) == 0 {
		return nil, ErrEmpty
	}
	for _, l := range leaves {
		if len(l) != HashSize {
			return nil, errors.New("merkle: lá phải đúng 32 byte")
		}
	}
	return root(leaves), nil
}

func root(leaves [][]byte) []byte {
	if len(leaves) == 1 {
		return append([]byte(nil), leaves[0]...)
	}
	k := split(len(leaves))
	return node(root(leaves[:k]), root(leaves[k:]))
}

// Proof trả đường dẫn của lá thứ index.
func Proof(leaves [][]byte, index int) ([][]byte, error) {
	if index < 0 || index >= len(leaves) {
		return nil, errors.New("merkle: chỉ số lá ngoài lô")
	}
	if _, err := Root(leaves); err != nil {
		return nil, err
	}
	return path(index, leaves), nil
}

func path(m int, leaves [][]byte) [][]byte {
	if len(leaves) <= 1 {
		return [][]byte{}
	}
	k := split(len(leaves))
	if m < k {
		return append(path(m, leaves[:k]), root(leaves[k:]))
	}
	return append(path(m-k, leaves[k:]), root(leaves[:k]))
}

// Verify kiểm lá leaf ở vị trí index trong lô size lá có gốc rootHash qua đường dẫn proof.
func Verify(leaf []byte, index, size int, proof [][]byte, rootHash []byte) bool {
	if index < 0 || index >= size || len(leaf) != HashSize {
		return false
	}
	fn, sn := index, size-1
	r := append([]byte(nil), leaf...)
	for _, p := range proof {
		if sn == 0 || len(p) != HashSize {
			return false
		}
		if fn&1 == 1 || fn == sn {
			r = node(p, r)
			for fn&1 == 0 && fn != 0 {
				fn >>= 1
				sn >>= 1
			}
		} else {
			r = node(r, p)
		}
		fn >>= 1
		sn >>= 1
	}
	return sn == 0 && bytes.Equal(r, rootHash)
}
