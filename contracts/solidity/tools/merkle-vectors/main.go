// Sinh test/MerkleVectors.sol từ chính gói merkle của blockchain-service (lớp 1), để kiểm hàm
// verifyProof của hợp đồng nhận đúng gốc và đường dẫn mà lớp 1 tạo ra. Chạy qua
// ../../sinh-vector-merkle.sh, không chạy tay: script chép services-go/blockchain/internal/merkle
// vào một mô-đun tạm cạnh tệp này.
package main

import (
	"crypto/sha256"
	"encoding/hex"
	"fmt"
	"os"
	"strings"

	"vectors/merkle"
)

// Kích thước lô được thử: lô một bản ghi (lớp tức thời), luỹ thừa của 2, và lô lệch nhiều tầng.
var sizes = []int{1, 2, 3, 4, 5, 7, 8, 13}

func leaf(i int) []byte {
	h := sha256.Sum256([]byte(fmt.Sprintf("T5.1-leaf-%d", i)))
	return h[:]
}

func hx(b []byte) string { return "0x" + hex.EncodeToString(b) }

func main() {
	var b strings.Builder
	b.WriteString(`// SPDX-License-Identifier: UNLICENSED
// TỆP SINH TỰ ĐỘNG bằng contracts/solidity/sinh-vector-merkle.sh từ
// services-go/blockchain/internal/merkle (lớp 1). Không sửa tay.
pragma solidity 0.8.28;

struct MerkleCase {
    uint256 size;
    uint256 index;
    bytes32 leaf;
    bytes32 root;
    bytes32[] proof;
}

library MerkleVectors {
    function cases() internal pure returns (MerkleCase[] memory c) {
`)
	total := 0
	for _, n := range sizes {
		total += n
	}
	fmt.Fprintf(&b, "        c = new MerkleCase[](%d);\n        bytes32[] memory p;\n", total)
	k := 0
	for _, n := range sizes {
		leaves := make([][]byte, n)
		for i := range leaves {
			leaves[i] = leaf(i)
		}
		root, err := merkle.Root(leaves)
		if err != nil {
			panic(err)
		}
		for i := 0; i < n; i++ {
			proof, err := merkle.Proof(leaves, i)
			if err != nil {
				panic(err)
			}
			if !merkle.Verify(leaves[i], i, n, proof, root) {
				panic("merkle.Verify của lớp 1 không nhận đường dẫn của chính nó")
			}
			fmt.Fprintf(&b, "        p = new bytes32[](%d);\n", len(proof))
			for j, s := range proof {
				fmt.Fprintf(&b, "        p[%d] = %s;\n", j, hx(s))
			}
			fmt.Fprintf(&b, "        c[%d] = MerkleCase(%d, %d, %s, %s, p);\n", k, n, i, hx(leaves[i]), hx(root))
			k++
		}
	}
	b.WriteString("    }\n}\n")
	if _, err := os.Stdout.WriteString(b.String()); err != nil {
		panic(err)
	}
}
