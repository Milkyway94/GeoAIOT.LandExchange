// SPDX-License-Identifier: UNLICENSED
pragma solidity 0.8.28;

/// @title AnchorRegistry — hợp đồng ghi mốc của lớp 2 (mạng Besu cấp thành phố) và lớp 3 (NDAChain).
///
/// @notice Chỉ ghi gốc Merkle và mã băm. Không có dữ liệu cá nhân, không có nội dung hồ sơ, không
/// có số tiền (docs/09 mục 9.6 "Ghi mốc cái gì", docs/05 quy tắc `besu_hash_only`).
///
/// Một lô ghi mốc trên chuỗi khối là một dòng `blockchain.blockchain_anchor` có
/// `network = 'besu'` (hoặc `'ndachain'` từ Pha 3). Khoá của lô là `anchor_group_id` (uuid, 16
/// byte): giá trị dùng chung giữa các lớp của cùng một lô logic, nên đối chiếu được với lớp 1
/// (`cross_check_status`) và giữ nguyên khi di trú sang NDAChain.
///
/// Định dạng cây Merkle là phiên bản 1 của docs/09 mục 9.6 ("Định dạng cây Merkle và bằng chứng"),
/// đúng hiện thực `services-go/blockchain/internal/merkle`: lá là `record_hash` dùng nguyên, nút
/// trong là SHA-256(0x01 || trái || phải), chia cây theo RFC 9162 mục 2.1.1.
///
/// Thiết kế dưới đây là ĐỀ XUẤT của tài liệu (task T5.1), không phải bản chốt của chủ đầu tư:
///  - Không có hàm sửa, xoá mốc; không có cờ tạm dừng; không có proxy nâng cấp. Đổi hợp đồng là
///    deploy hợp đồng mới và đổi địa chỉ trong cấu hình của `blockchain-service` (docs/02 mục 6.3).
///  - Người ghi là danh sách địa chỉ được cấp (tài khoản ký giao dịch của `blockchain-service`).
///    Không bớt được người ghi cuối cùng, nên quản trị hợp đồng không biến được việc bớt người ghi
///    thành công tắc tắt ghi mốc (CLAUDE.md ràng buộc 6).
///  - Một địa chỉ quản trị, chuyển giao hai bước, không từ bỏ được. Ai giữ khoá quản trị, có dùng
///    ví đa chữ ký giữa các cơ quan vận hành validator hay không: CẦN CHỐT CC-213.
contract AnchorRegistry {
    /// @notice Phiên bản định dạng cây Merkle mà hợp đồng này nhận (docs/09 mục 9.6). Đổi định dạng
    /// thì deploy hợp đồng mới, không ghi lẫn hai định dạng trong một hợp đồng.
    uint16 public constant MERKLE_FORMAT_VERSION = 1;

    /// @dev Tiền tố nút trong của cây Merkle (docs/09 mục 9.6).
    bytes1 private constant NODE_PREFIX = 0x01;

    /// @notice Một lô đã ghi mốc. `anchoredAt` là mốc thời gian khối (giây Unix, UTC).
    struct Anchor {
        bytes32 merkleRoot;
        uint64 seq;
        uint64 anchoredAt;
        uint64 blockNumber;
        uint32 eventCount;
        address submitter;
    }

    address public admin;
    address public pendingAdmin;
    uint256 public writerCount;
    mapping(address => bool) public isWriter;

    /// @notice Số lô đã ghi. Lô thứ i (đếm từ 0) có `seq = i`; dùng để liệt kê khi di trú.
    uint64 public anchorCount;

    mapping(bytes16 => Anchor) private anchors;
    mapping(bytes32 => bytes16) private groupIdByRoot;
    mapping(uint64 => bytes16) private groupIdBySeq;

    /// @notice Phát mỗi lần ghi mốc thành công; dùng để đối chiếu với `blockchain_anchor`.
    event AnchorRecorded(
        bytes16 indexed anchorGroupId,
        bytes32 indexed merkleRoot,
        uint64 indexed seq,
        uint32 eventCount,
        uint64 anchoredAt,
        address submitter
    );
    event WriterAdded(address indexed writer, address indexed by);
    event WriterRemoved(address indexed writer, address indexed by);
    event AdminTransferStarted(address indexed currentAdmin, address indexed pendingAdmin);
    event AdminTransferred(address indexed previousAdmin, address indexed newAdmin);

    error NotAdmin(address caller);
    error NotPendingAdmin(address caller);
    error NotWriter(address caller);
    error ZeroAddress();
    error WriterAlreadyAdded(address writer);
    error WriterNotFound(address writer);
    error LastWriterCannotBeRemoved(address writer);
    error InvalidAnchorGroupId();
    error InvalidMerkleRoot();
    error InvalidEventCount();
    /// @notice Lô đã ghi với đúng gốc này: lần gửi lại sau khi mất biên nhận. Không phải sự cố.
    error AnchorAlreadyRecorded(bytes16 anchorGroupId);
    /// @notice Lô đã ghi với gốc khác: sự cố toàn vẹn (docs/09 mục 9.10), không tự ghi lại.
    error AnchorConflict(bytes16 anchorGroupId, bytes32 storedRoot, bytes32 submittedRoot);
    /// @notice Gốc này đã ghi cho một lô khác: sự cố toàn vẹn, không tự ghi lại.
    error MerkleRootAlreadyAnchored(bytes32 merkleRoot, bytes16 existingAnchorGroupId);
    error AnchorNotFound(bytes16 anchorGroupId);
    error SeqOutOfRange(uint64 seq);

    modifier onlyAdmin() {
        _checkAdmin();
        _;
    }

    modifier onlyWriter() {
        _checkWriter();
        _;
    }

    /// @param initialAdmin địa chỉ quản trị (CC-213).
    /// @param initialWriter tài khoản ký giao dịch của `blockchain-service`.
    constructor(address initialAdmin, address initialWriter) {
        if (initialAdmin == address(0) || initialWriter == address(0)) revert ZeroAddress();
        admin = initialAdmin;
        emit AdminTransferred(address(0), initialAdmin);
        _addWriter(initialWriter, initialAdmin);
    }

    // ---------------------------------------------------------------- ghi mốc

    /// @notice Ghi mốc một lô. Mỗi `anchorGroupId` và mỗi `merkleRoot` ghi đúng một lần.
    /// @param anchorGroupId `blockchain_anchor.anchor_group_id` (uuid, 16 byte theo thứ tự RFC 4122).
    /// @param merkleRoot `blockchain_anchor.merkle_root` (32 byte).
    /// @param eventCount `blockchain_anchor.event_count` (số lá, > 0).
    /// @return seq số thứ tự của lô trong hợp đồng.
    function anchor(bytes16 anchorGroupId, bytes32 merkleRoot, uint32 eventCount)
        external
        onlyWriter
        returns (uint64 seq)
    {
        if (anchorGroupId == bytes16(0)) revert InvalidAnchorGroupId();
        if (merkleRoot == bytes32(0)) revert InvalidMerkleRoot();
        if (eventCount == 0) revert InvalidEventCount();

        Anchor storage existing = anchors[anchorGroupId];
        if (existing.merkleRoot != bytes32(0)) {
            if (existing.merkleRoot == merkleRoot) revert AnchorAlreadyRecorded(anchorGroupId);
            revert AnchorConflict(anchorGroupId, existing.merkleRoot, merkleRoot);
        }
        bytes16 rootOwner = groupIdByRoot[merkleRoot];
        if (rootOwner != bytes16(0)) revert MerkleRootAlreadyAnchored(merkleRoot, rootOwner);

        seq = anchorCount;
        anchorCount = seq + 1;
        uint64 at = uint64(block.timestamp);
        anchors[anchorGroupId] = Anchor({
            merkleRoot: merkleRoot,
            seq: seq,
            anchoredAt: at,
            blockNumber: uint64(block.number),
            eventCount: eventCount,
            submitter: msg.sender
        });
        groupIdByRoot[merkleRoot] = anchorGroupId;
        groupIdBySeq[seq] = anchorGroupId;

        emit AnchorRecorded(anchorGroupId, merkleRoot, seq, eventCount, at, msg.sender);
    }

    // ---------------------------------------------------------------- tra cứu

    /// @notice Lô đã được ghi mốc hay chưa.
    function isAnchored(bytes16 anchorGroupId) external view returns (bool) {
        return anchors[anchorGroupId].merkleRoot != bytes32(0);
    }

    /// @notice Đọc một lô; chưa ghi thì revert `AnchorNotFound`.
    function getAnchor(bytes16 anchorGroupId) public view returns (Anchor memory a) {
        a = anchors[anchorGroupId];
        if (a.merkleRoot == bytes32(0)) revert AnchorNotFound(anchorGroupId);
    }

    /// @notice Lô chứa gốc Merkle này; chưa ghi thì trả 0.
    function anchorGroupIdOf(bytes32 merkleRoot) external view returns (bytes16) {
        return groupIdByRoot[merkleRoot];
    }

    /// @notice Lô có số thứ tự `seq`.
    function anchorGroupIdAt(uint64 seq) external view returns (bytes16) {
        if (seq >= anchorCount) revert SeqOutOfRange(seq);
        return groupIdBySeq[seq];
    }

    /// @notice Kiểm bản ghi có mã băm `leaf` nằm ở vị trí `leafIndex` của lô đã ghi mốc, qua đường
    /// dẫn `proof` (`anchor_record_link.merkle_proof`), theo RFC 9162 mục 2.1.3.2.
    function verifyInclusion(bytes16 anchorGroupId, bytes32 leaf, uint256 leafIndex, bytes32[] calldata proof)
        external
        view
        returns (bool)
    {
        Anchor memory a = getAnchor(anchorGroupId);
        return verifyProof(leaf, leafIndex, a.eventCount, proof, a.merkleRoot);
    }

    /// @notice Kiểm đường dẫn Merkle độc lập với dữ liệu đã ghi; cùng thuật toán với
    /// `merkle.Verify` của `blockchain-service`.
    function verifyProof(bytes32 leaf, uint256 leafIndex, uint256 treeSize, bytes32[] calldata proof, bytes32 root)
        public
        pure
        returns (bool)
    {
        if (leafIndex >= treeSize) return false;
        uint256 fn = leafIndex;
        uint256 sn = treeSize - 1;
        bytes32 r = leaf;
        for (uint256 i = 0; i < proof.length; ++i) {
            if (sn == 0) return false;
            if (fn & 1 == 1 || fn == sn) {
                r = sha256(abi.encodePacked(NODE_PREFIX, proof[i], r));
                while (fn & 1 == 0 && fn != 0) {
                    fn >>= 1;
                    sn >>= 1;
                }
            } else {
                r = sha256(abi.encodePacked(NODE_PREFIX, r, proof[i]));
            }
            fn >>= 1;
            sn >>= 1;
        }
        return sn == 0 && r == root;
    }

    // ---------------------------------------------------------------- quản trị người ghi

    /// @notice Cấp quyền ghi cho một địa chỉ (ví dụ khi thay khoá ký của `blockchain-service`).
    function addWriter(address writer) external onlyAdmin {
        _addWriter(writer, msg.sender);
    }

    /// @notice Thu quyền ghi. Không thu được người ghi cuối cùng: thay khoá thì thêm khoá mới trước.
    function removeWriter(address writer) external onlyAdmin {
        if (!isWriter[writer]) revert WriterNotFound(writer);
        if (writerCount == 1) revert LastWriterCannotBeRemoved(writer);
        isWriter[writer] = false;
        writerCount -= 1;
        emit WriterRemoved(writer, msg.sender);
    }

    /// @notice Bước một của chuyển quyền quản trị. Gọi lại với địa chỉ khác thì thay đề cử cũ.
    function transferAdmin(address newAdmin) external onlyAdmin {
        if (newAdmin == address(0)) revert ZeroAddress();
        pendingAdmin = newAdmin;
        emit AdminTransferStarted(admin, newAdmin);
    }

    /// @notice Bước hai: địa chỉ được đề cử nhận quyền quản trị.
    function acceptAdmin() external {
        if (msg.sender != pendingAdmin) revert NotPendingAdmin(msg.sender);
        address previous = admin;
        admin = msg.sender;
        pendingAdmin = address(0);
        emit AdminTransferred(previous, msg.sender);
    }

    function _checkAdmin() private view {
        if (msg.sender != admin) revert NotAdmin(msg.sender);
    }

    function _checkWriter() private view {
        if (!isWriter[msg.sender]) revert NotWriter(msg.sender);
    }

    function _addWriter(address writer, address by) private {
        if (writer == address(0)) revert ZeroAddress();
        if (isWriter[writer]) revert WriterAlreadyAdded(writer);
        isWriter[writer] = true;
        writerCount += 1;
        emit WriterAdded(writer, by);
    }
}
