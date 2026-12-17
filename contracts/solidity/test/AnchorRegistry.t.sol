// SPDX-License-Identifier: UNLICENSED
pragma solidity 0.8.28;

import {AnchorRegistry} from "../src/AnchorRegistry.sol";
import {TestBase} from "./Vm.sol";
import {MerkleCase, MerkleVectors} from "./MerkleVectors.sol";

contract AnchorRegistryTest is TestBase {
    AnchorRegistry internal reg;

    address internal constant ADMIN = address(0xA11CE);
    address internal constant WRITER = address(0xB10C);
    address internal constant WRITER2 = address(0xB10D);
    address internal constant STRANGER = address(0x5757);

    // anchor_group_id dạng uuid 16 byte.
    bytes16 internal constant G1 = bytes16(0x0190f6a2c3d47e8f9a0b1c2d3e4f5a6b);
    bytes16 internal constant G2 = bytes16(0x0190f6a2c3d47e8f9a0b1c2d3e4f5a6c);
    // immutable, không phải constant: constant gọi lại tiền biên dịch sha256 ở mỗi lần dùng, làm lệch
    // vm.prank và vm.expectRevert.
    bytes32 internal immutable R1 = sha256("root-1");
    bytes32 internal immutable R2 = sha256("root-2");

    function setUp() public {
        reg = new AnchorRegistry(ADMIN, WRITER);
    }

    // ------------------------------------------------------------ khởi tạo

    function testConstructorState() public view {
        assertEq(reg.admin(), ADMIN, "admin");
        assertEq(reg.pendingAdmin(), address(0), "pendingAdmin");
        assertTrue(reg.isWriter(WRITER), unicode"writer ban đầu");
        assertEq(reg.writerCount(), 1, "writerCount");
        assertEq(reg.anchorCount(), 0, "anchorCount");
        assertEq(reg.MERKLE_FORMAT_VERSION(), 1, unicode"định dạng Merkle");
    }

    function testConstructorEmitsEvents() public {
        vm.expectEmit(true, true, false, true, _predictNext());
        emit AnchorRegistry.AdminTransferred(address(0), ADMIN);
        vm.expectEmit(true, true, false, true, _predictNext());
        emit AnchorRegistry.WriterAdded(WRITER, ADMIN);
        new AnchorRegistry(ADMIN, WRITER);
    }

    function testConstructorRejectsZeroAdmin() public {
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.ZeroAddress.selector));
        new AnchorRegistry(address(0), WRITER);
    }

    function testConstructorRejectsZeroWriter() public {
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.ZeroAddress.selector));
        new AnchorRegistry(ADMIN, address(0));
    }

    // ------------------------------------------------------------ ghi mốc

    function testAnchorStoresBatch() public {
        vm.warp(1_765_000_000);
        vm.roll(4242);
        vm.prank(WRITER);
        uint64 seq = reg.anchor(G1, R1, 17);

        assertEq(seq, 0, unicode"seq lô đầu");
        assertEq(reg.anchorCount(), 1, "anchorCount");
        assertTrue(reg.isAnchored(G1), "isAnchored");
        AnchorRegistry.Anchor memory a = reg.getAnchor(G1);
        assertEq(a.merkleRoot, R1, "merkleRoot");
        assertEq(a.seq, 0, "seq");
        assertEq(a.anchoredAt, 1_765_000_000, unicode"anchoredAt là mốc thời gian khối");
        assertEq(a.blockNumber, 4242, "blockNumber");
        assertEq(a.eventCount, 17, "eventCount");
        assertEq(a.submitter, WRITER, "submitter");
        assertEqGroupId(reg.anchorGroupIdOf(R1), G1, unicode"tra theo gốc");
        assertEqGroupId(reg.anchorGroupIdAt(0), G1, "tra theo seq");
    }

    function testAnchorEmitsEvent() public {
        vm.warp(1_765_000_123);
        vm.expectEmit(true, true, true, true, address(reg));
        emit AnchorRegistry.AnchorRecorded(G1, R1, 0, 3, 1_765_000_123, WRITER);
        vm.prank(WRITER);
        reg.anchor(G1, R1, 3);

        vm.expectEmit(true, true, true, true, address(reg));
        emit AnchorRegistry.AnchorRecorded(G2, R2, 1, 1, 1_765_000_123, WRITER);
        vm.prank(WRITER);
        reg.anchor(G2, R2, 1);
    }

    function testSeqIncrements() public {
        vm.startPrank(WRITER);
        assertEq(reg.anchor(G1, R1, 1), 0, "seq 0");
        assertEq(reg.anchor(G2, R2, 1), 1, "seq 1");
        vm.stopPrank();
        assertEq(reg.anchorCount(), 2, "anchorCount");
        assertEqGroupId(reg.anchorGroupIdAt(1), G2, unicode"seq 1 là G2");
    }

    function testResubmitSameRootIsRejectedAsAlreadyRecorded() public {
        vm.startPrank(WRITER);
        reg.anchor(G1, R1, 2);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.AnchorAlreadyRecorded.selector, G1));
        reg.anchor(G1, R1, 2);
        vm.stopPrank();
        assertEq(reg.anchorCount(), 1, unicode"không tăng anchorCount");
    }

    function testOverwriteWithOtherRootIsConflict() public {
        vm.startPrank(WRITER);
        reg.anchor(G1, R1, 2);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.AnchorConflict.selector, G1, R1, R2));
        reg.anchor(G1, R2, 2);
        vm.stopPrank();
        assertEq(reg.getAnchor(G1).merkleRoot, R1, unicode"gốc cũ giữ nguyên");
    }

    function testSameRootUnderOtherGroupIsRejected() public {
        vm.startPrank(WRITER);
        reg.anchor(G1, R1, 2);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.MerkleRootAlreadyAnchored.selector, R1, G1));
        reg.anchor(G2, R1, 2);
        vm.stopPrank();
        assertTrue(!reg.isAnchored(G2), unicode"G2 chưa ghi");
    }

    function testRejectsZeroGroupId() public {
        vm.prank(WRITER);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.InvalidAnchorGroupId.selector));
        reg.anchor(bytes16(0), R1, 1);
    }

    function testRejectsZeroRoot() public {
        vm.prank(WRITER);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.InvalidMerkleRoot.selector));
        reg.anchor(G1, bytes32(0), 1);
    }

    function testRejectsZeroEventCount() public {
        vm.prank(WRITER);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.InvalidEventCount.selector));
        reg.anchor(G1, R1, 0);
    }

    function testStrangerCannotAnchor() public {
        vm.prank(STRANGER);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.NotWriter.selector, STRANGER));
        reg.anchor(G1, R1, 1);
    }

    function testAdminIsNotWriter() public {
        vm.prank(ADMIN);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.NotWriter.selector, ADMIN));
        reg.anchor(G1, R1, 1);
    }

    function testFuzzNonWriterCannotAnchor(address caller, bytes16 g, bytes32 r, uint32 n) public {
        vm.assume(caller != WRITER);
        vm.prank(caller);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.NotWriter.selector, caller));
        reg.anchor(g, r, n);
    }

    function testFuzzAnchorRoundTrip(bytes16 g, bytes32 r, uint32 n) public {
        vm.assume(g != bytes16(0) && r != bytes32(0) && n != 0);
        vm.prank(WRITER);
        reg.anchor(g, r, n);
        AnchorRegistry.Anchor memory a = reg.getAnchor(g);
        assertEq(a.merkleRoot, r, "merkleRoot");
        assertEq(a.eventCount, n, "eventCount");
        assertEqGroupId(reg.anchorGroupIdOf(r), g, unicode"tra theo gốc");
    }

    // ------------------------------------------------------------ tra cứu

    function testGetAnchorNotFound() public {
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.AnchorNotFound.selector, G1));
        reg.getAnchor(G1);
    }

    function testLookupsOfUnknownValues() public {
        assertTrue(!reg.isAnchored(G1), "isAnchored");
        assertEqGroupId(reg.anchorGroupIdOf(R1), bytes16(0), unicode"gốc chưa ghi trả 0");
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.SeqOutOfRange.selector, uint64(0)));
        reg.anchorGroupIdAt(0);
    }

    function testVerifyInclusionUnknownGroup() public {
        bytes32[] memory proof = new bytes32[](0);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.AnchorNotFound.selector, G1));
        reg.verifyInclusion(G1, R1, 0, proof);
    }

    // ------------------------------------------------------------ cây Merkle của lớp 1

    function testVerifyProofMatchesLayerOneVectors() public view {
        MerkleCase[] memory cs = MerkleVectors.cases();
        assertTrue(cs.length > 0, unicode"có vector");
        for (uint256 i = 0; i < cs.length; ++i) {
            MerkleCase memory c = cs[i];
            assertTrue(
                reg.verifyProof(c.leaf, c.index, c.size, c.proof, c.root),
                unicode"đường dẫn của lớp 1 phải khớp"
            );
            assertTrue(
                !reg.verifyProof(c.leaf ^ bytes32(uint256(1)), c.index, c.size, c.proof, c.root),
                unicode"lá bị sửa"
            );
            assertTrue(!reg.verifyProof(c.leaf, c.size, c.size, c.proof, c.root), unicode"chỉ số ngoài lô");
            if (c.size > 1) {
                assertTrue(
                    !reg.verifyProof(c.leaf, (c.index + 1) % c.size, c.size, c.proof, c.root), unicode"sai chỉ số"
                );
            }
            bytes32[] memory longer = new bytes32[](c.proof.length + 1);
            for (uint256 j = 0; j < c.proof.length; ++j) {
                longer[j] = c.proof[j];
            }
            longer[c.proof.length] = c.root;
            assertTrue(
                !reg.verifyProof(c.leaf, c.index, c.size, longer, c.root), unicode"đường dẫn thừa phần tử"
            );
        }
    }

    function testSingleRecordBatchRootIsRecordHash() public {
        // Lô tức thời một bản ghi: merkle_root bằng record_hash, đường dẫn rỗng (docs/09 mục 9.6).
        bytes32 recordHash = sha256("record");
        vm.prank(WRITER);
        reg.anchor(G1, recordHash, 1);
        bytes32[] memory proof = new bytes32[](0);
        assertTrue(reg.verifyInclusion(G1, recordHash, 0, proof), unicode"lá duy nhất");
        assertTrue(!reg.verifyInclusion(G1, sha256(unicode"khác"), 0, proof), unicode"lá khác");
    }

    function testVerifyInclusionOnAnchoredLayerOneBatch() public {
        MerkleCase[] memory cs = MerkleVectors.cases();
        MerkleCase memory last = cs[cs.length - 1];
        vm.prank(WRITER);
        reg.anchor(G1, last.root, uint32(last.size));
        for (uint256 i = 0; i < cs.length; ++i) {
            MerkleCase memory c = cs[i];
            if (c.root != last.root) continue;
            assertTrue(reg.verifyInclusion(G1, c.leaf, c.index, c.proof), unicode"bản ghi thuộc lô đã ghi mốc");
        }
    }

    // ------------------------------------------------------------ quản trị người ghi

    function testAdminAddsWriter() public {
        vm.expectEmit(true, true, false, true, address(reg));
        emit AnchorRegistry.WriterAdded(WRITER2, ADMIN);
        vm.prank(ADMIN);
        reg.addWriter(WRITER2);
        assertTrue(reg.isWriter(WRITER2), unicode"đã thêm");
        assertEq(reg.writerCount(), 2, "writerCount");
        vm.prank(WRITER2);
        reg.anchor(G1, R1, 1);
        assertEq(reg.getAnchor(G1).submitter, WRITER2, "submitter");
    }

    function testRotateWriterKey() public {
        vm.startPrank(ADMIN);
        reg.addWriter(WRITER2);
        vm.expectEmit(true, true, false, true, address(reg));
        emit AnchorRegistry.WriterRemoved(WRITER, ADMIN);
        reg.removeWriter(WRITER);
        vm.stopPrank();
        assertTrue(!reg.isWriter(WRITER), unicode"khoá cũ bị thu");
        assertEq(reg.writerCount(), 1, "writerCount");
        vm.prank(WRITER);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.NotWriter.selector, WRITER));
        reg.anchor(G1, R1, 1);
        vm.prank(WRITER2);
        reg.anchor(G1, R1, 1);
    }

    function testCannotRemoveLastWriter() public {
        vm.prank(ADMIN);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.LastWriterCannotBeRemoved.selector, WRITER));
        reg.removeWriter(WRITER);
        assertTrue(reg.isWriter(WRITER), unicode"vẫn còn người ghi");
    }

    function testStrangerCannotManageWriters() public {
        vm.startPrank(STRANGER);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.NotAdmin.selector, STRANGER));
        reg.addWriter(STRANGER);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.NotAdmin.selector, STRANGER));
        reg.removeWriter(WRITER);
        vm.stopPrank();
    }

    function testWriterCannotManageWriters() public {
        vm.prank(WRITER);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.NotAdmin.selector, WRITER));
        reg.addWriter(WRITER2);
    }

    function testAddWriterValidation() public {
        vm.startPrank(ADMIN);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.ZeroAddress.selector));
        reg.addWriter(address(0));
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.WriterAlreadyAdded.selector, WRITER));
        reg.addWriter(WRITER);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.WriterNotFound.selector, STRANGER));
        reg.removeWriter(STRANGER);
        vm.stopPrank();
    }

    // ------------------------------------------------------------ chuyển quyền quản trị

    function testAdminTransferTwoStep() public {
        vm.expectEmit(true, true, false, true, address(reg));
        emit AnchorRegistry.AdminTransferStarted(ADMIN, STRANGER);
        vm.prank(ADMIN);
        reg.transferAdmin(STRANGER);
        assertEq(reg.admin(), ADMIN, unicode"chưa đổi trước khi nhận");
        assertEq(reg.pendingAdmin(), STRANGER, "pendingAdmin");

        vm.expectEmit(true, true, false, true, address(reg));
        emit AnchorRegistry.AdminTransferred(ADMIN, STRANGER);
        vm.prank(STRANGER);
        reg.acceptAdmin();
        assertEq(reg.admin(), STRANGER, unicode"admin mới");
        assertEq(reg.pendingAdmin(), address(0), unicode"xoá pendingAdmin");

        vm.prank(ADMIN);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.NotAdmin.selector, ADMIN));
        reg.addWriter(WRITER2);
        vm.prank(STRANGER);
        reg.addWriter(WRITER2);
    }

    function testOnlyPendingAdminCanAccept() public {
        vm.prank(ADMIN);
        reg.transferAdmin(STRANGER);
        vm.prank(WRITER);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.NotPendingAdmin.selector, WRITER));
        reg.acceptAdmin();
    }

    function testAcceptWithoutTransferFails() public {
        vm.prank(STRANGER);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.NotPendingAdmin.selector, STRANGER));
        reg.acceptAdmin();
    }

    function testTransferAdminValidation() public {
        vm.prank(ADMIN);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.ZeroAddress.selector));
        reg.transferAdmin(address(0));
        vm.prank(STRANGER);
        vm.expectRevert(abi.encodeWithSelector(AnchorRegistry.NotAdmin.selector, STRANGER));
        reg.transferAdmin(STRANGER);
    }

    function testAdminChangeDoesNotTouchAnchors() public {
        vm.prank(WRITER);
        reg.anchor(G1, R1, 4);
        vm.prank(ADMIN);
        reg.transferAdmin(STRANGER);
        vm.prank(STRANGER);
        reg.acceptAdmin();
        assertEq(reg.getAnchor(G1).merkleRoot, R1, unicode"mốc giữ nguyên");
        vm.prank(WRITER);
        reg.anchor(G2, R2, 1);
        assertEq(reg.anchorCount(), 2, unicode"người ghi vẫn ghi được");
    }

    // ------------------------------------------------------------ tiện ích

    /// Địa chỉ của hợp đồng kế tiếp mà hợp đồng kiểm thử này tạo.
    function _predictNext() private view returns (address) {
        return vm.computeCreateAddress(address(this), vm.getNonce(address(this)));
    }
}
