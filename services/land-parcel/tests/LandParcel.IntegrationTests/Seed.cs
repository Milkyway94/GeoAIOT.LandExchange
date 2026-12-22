namespace LandParcel.IntegrationTests;

/// <summary>
/// DỮ LIỆU GIẢ LẬP cho kiểm thử: mã, tên đơn vị, thửa, chủ sử dụng, toạ độ đều không phải số liệu thật.
/// Nạp bằng siêu người dùng postgres (như tiến trình đồng bộ iLIS của integration-gateway sẽ làm);
/// service chạy bằng svc_land_parcel.
/// </summary>
internal static class Seed
{
    public static readonly Guid ParcelTa1 = Guid.Parse("0195f000-0000-7000-8000-000000000001");
    public static readonly Guid ParcelTaLock = Guid.Parse("0195f000-0000-7000-8000-000000000002");
    public static readonly Guid ParcelTaRedeliver = Guid.Parse("0195f000-0000-7000-8000-000000000003");
    public static readonly Guid ParcelNk1 = Guid.Parse("0195f000-0000-7000-8000-000000000011");
    public static readonly Guid ParcelLegacyConfirm = Guid.Parse("0195f000-0000-7000-8000-000000000012");
    public static readonly Guid ParcelLegacyLookup = Guid.Parse("0195f000-0000-7000-8000-000000000013");
    public static readonly Guid SyncErrorLock = Guid.Parse("0195f000-0000-7000-8000-0000000000e1");
    public static readonly Guid SyncErrorRedeliver = Guid.Parse("0195f000-0000-7000-8000-0000000000e2");
    public static readonly Guid CitizenOwnerTa1 = Guid.Parse("0195f000-0000-7000-8000-0000000000c1");
    public static readonly Guid CitizenOther = Guid.Parse("0195f000-0000-7000-8000-0000000000c2");

    /// <summary>Công dân đứng tên thửa GL-TA-056 (SetParcelCaseHold, MyParcel.open_case, QT-P7).</summary>
    public static readonly Guid CitizenCaseHold = Guid.Parse("0195f000-0000-7000-8000-0000000000c3");
    public static readonly Guid ParcelSnapshot = Guid.Parse("0195f000-0000-7000-8000-000000000021");
    public static readonly Guid ParcelSnapshotRedeliver = Guid.Parse("0195f000-0000-7000-8000-000000000022");
    public static readonly Guid ParcelRestrictCreate = Guid.Parse("0195f000-0000-7000-8000-000000000031");
    public static readonly Guid ParcelRestrictPending = Guid.Parse("0195f000-0000-7000-8000-000000000032");
    public static readonly Guid ParcelRestrictExpiry = Guid.Parse("0195f000-0000-7000-8000-000000000033");
    public static readonly Guid ParcelRestrictNk = Guid.Parse("0195f000-0000-7000-8000-000000000041");
    public static readonly Guid RestrictionPending = Guid.Parse("0195f000-0000-7000-8000-0000000000d2");
    public static readonly Guid RestrictionExpiry = Guid.Parse("0195f000-0000-7000-8000-0000000000d3");
    public static readonly Guid RestrictionNk = Guid.Parse("0195f000-0000-7000-8000-0000000000d4");
    public static readonly Guid ParcelRestrictSignature = Guid.Parse("0195f000-0000-7000-8000-000000000034");
    public static readonly Guid RestrictionSignature = Guid.Parse("0195f000-0000-7000-8000-0000000000d5");
    public const string IlisSnapshot = "GL-ILIS-021";
    public const string IlisSnapshotRedeliver = "GL-ILIS-022";
    public static readonly Guid ParcelSnapshotStale = Guid.Parse("0195f000-0000-7000-8000-000000000023");
    public const string IlisSnapshotStale = "GL-ILIS-023";
    public static readonly Guid ParcelSnapshotUtc7 = Guid.Parse("0195f000-0000-7000-8000-000000000024");
    public const string IlisSnapshotUtc7 = "GL-ILIS-024";

    // Giấy chứng nhận bị thay (T4.13, G-21): thửa có sẵn một giấy issued, ảnh iLIS báo giấy đó replaced.
    public static readonly Guid ParcelSnapshotReplaced = Guid.Parse("0195f000-0000-7000-8000-000000000025");
    public const string IlisSnapshotReplaced = "GL-ILIS-025";

    // Đồng bộ lại cùng thửa hai lần (G-05, T4.37): mỗi quyết định một bản ghi ghi mốc.
    public static readonly Guid ParcelSnapshotResync = Guid.Parse("0195f000-0000-7000-8000-000000000026");
    public const string IlisSnapshotResync = "GL-ILIS-026";

    // Quyết định xử lý lỗi đồng bộ (sync.error_resolved) và SetParcelCaseHold (giả lập).
    public static readonly Guid ParcelResolveOwner = Guid.Parse("0195f000-0000-7000-8000-000000000051");
    public static readonly Guid ParcelResolveArea = Guid.Parse("0195f000-0000-7000-8000-000000000052");
    public static readonly Guid ParcelResolveAddress = Guid.Parse("0195f000-0000-7000-8000-000000000053");
    public static readonly Guid ParcelResolveDeferred = Guid.Parse("0195f000-0000-7000-8000-000000000054");
    public static readonly Guid ParcelResolveRestricted = Guid.Parse("0195f000-0000-7000-8000-000000000055");
    public static readonly Guid ParcelCaseHold = Guid.Parse("0195f000-0000-7000-8000-000000000056");
    public static readonly Guid ParcelCaseHoldRestricted = Guid.Parse("0195f000-0000-7000-8000-000000000057");
    public static readonly Guid ParcelResolveKafka = Guid.Parse("0195f000-0000-7000-8000-000000000058");
    public static readonly Guid SyncErrorResolveOwner = Guid.Parse("0195f000-0000-7000-8000-0000000005e1");
    public static readonly Guid SyncErrorResolveArea = Guid.Parse("0195f000-0000-7000-8000-0000000005e2");
    public static readonly Guid SyncErrorResolveAddress = Guid.Parse("0195f000-0000-7000-8000-0000000005e3");
    public static readonly Guid SyncErrorResolveDeferred = Guid.Parse("0195f000-0000-7000-8000-0000000005e4");
    public static readonly Guid SyncErrorResolveRestricted = Guid.Parse("0195f000-0000-7000-8000-0000000005e5");
    public static readonly Guid SyncErrorResolveKafka = Guid.Parse("0195f000-0000-7000-8000-0000000005e8");
    public const string IlisResolveOwner = "GL-ILIS-051";

    // POST /admin/parcels/{id}/resync (giả lập): áp được, có dấu hiệu lệch chủ, đang báo lệch, gateway không phản hồi.
    public static readonly Guid ParcelResyncApply = Guid.Parse("0195f000-0000-7000-8000-000000000061");
    public static readonly Guid ParcelResyncConflict = Guid.Parse("0195f000-0000-7000-8000-000000000062");
    public static readonly Guid ParcelResyncLocked = Guid.Parse("0195f000-0000-7000-8000-000000000063");
    public static readonly Guid ParcelResyncUnavailable = Guid.Parse("0195f000-0000-7000-8000-000000000064");
    public const string IlisResyncApply = "GL-ILIS-061";
    public const string IlisResyncConflict = "GL-ILIS-062";
    public const string IlisResyncLocked = "GL-ILIS-063";
    public const string ResyncOwnerHash = "5555555555555555555555555555555555555555555555555555555555555555";

    /// <summary>Băm giả lập (chuỗi lặp), không ứng với số định danh nào.</summary>
    public const string OldOwnerHash = "1111111111111111111111111111111111111111111111111111111111111111";
    public const string NewOwnerHash = "2222222222222222222222222222222222222222222222222222222222222222";

    public const string Sql = """
        -- DỮ LIỆU GIẢ LẬP (kiểm thử land-parcel-service).
        INSERT INTO land_parcel.admin_unit (code, name, short_code, level, parent_code, status, valid_from, valid_to, legal_basis, centroid, boundary) VALUES
          ('92L01', 'Phường Cũ Một (giả lập)', NULL, 'ward', '92', 'merged', '2008-01-01', '2025-07-01', 'Giả lập', NULL, NULL),
          ('92L02', 'Phường Cũ Hai (giả lập)', NULL, 'ward', '92', 'merged', '2008-01-01', '2025-07-01', 'Giả lập', NULL, NULL),
          ('92L03', 'Xã Cũ Ba (giả lập)', NULL, 'commune', '92', 'dissolved', '2008-01-01', '2025-07-01', 'Giả lập', NULL, NULL),
          ('92TA', 'Phường Tân An (giả lập)', 'TA', 'ward', '92', 'active', '2025-07-01', NULL, 'Nghị quyết 1668/NQ-UBTVQH15',
            ST_SetSRID(ST_MakePoint(105.78, 10.03), 4326),
            ST_Multi(ST_MakeEnvelope(105.77, 10.02, 105.79, 10.04, 4326))),
          ('92NK', 'Phường Ninh Kiều (giả lập)', 'NK', 'ward', '92', 'active', '2025-07-01', NULL, 'Nghị quyết 1668/NQ-UBTVQH15',
            ST_SetSRID(ST_MakePoint(105.80, 10.03), 4326),
            ST_Multi(ST_MakeEnvelope(105.79, 10.02, 105.81, 10.04, 4326))),
          ('92PD', 'Xã Phong Điền (giả lập)', 'PD', 'commune', '92', 'active', '2025-07-01', NULL, 'Nghị quyết 1668/NQ-UBTVQH15',
            ST_SetSRID(ST_MakePoint(105.65, 10.05), 4326),
            ST_Multi(ST_MakeEnvelope(105.60, 10.00, 105.70, 10.10, 4326)));

        INSERT INTO land_parcel.admin_unit_mapping (old_unit_code, new_unit_code, is_ambiguous, resolution_hint, effective_date, legal_basis) VALUES
          ('92L01', '92TA', false, NULL, '2025-07-01', 'Giả lập'),
          ('92L02', '92TA', false, NULL, '2025-07-01', 'Giả lập'),
          ('92L03', '92NK', true, 'Theo số tờ bản đồ (giả lập)', '2025-07-01', 'Giả lập'),
          ('92L03', '92PD', true, 'Theo số tờ bản đồ (giả lập)', '2025-07-01', 'Giả lập');

        INSERT INTO shared.land_parcel (id, parcel_code, map_sheet_no, parcel_no, admin_unit_code, address_text,
            legacy_address_text, legacy_admin_unit_code, address_resolution_status, land_type_code, area_m2, ownership_form,
            use_origin, term_type, trade_status, sync_status, synced_at, is_digitized) VALUES
          ('0195f000-0000-7000-8000-000000000001', 'GL-TA-001', '12', '148', '92TA', 'Số 1 đường Giả Lập', NULL, NULL, 'confirmed',
            'ODT', 125.40, 'sole', 'Giả lập', 'indefinite', 'tradable', 'matched', '2026-01-02T01:00:00Z', true),
          ('0195f000-0000-7000-8000-000000000002', 'GL-TA-002', '12', '149', '92TA', 'Số 2 đường Giả Lập', NULL, NULL, 'confirmed',
            'ODT', 80.00, 'sole', 'Giả lập', 'indefinite', 'tradable', 'matched', '2026-01-02T01:00:00Z', true),
          ('0195f000-0000-7000-8000-000000000003', 'GL-TA-003', '12', '150', '92TA', 'Số 3 đường Giả Lập', NULL, NULL, 'confirmed',
            'ODT', 90.00, 'sole', 'Giả lập', 'indefinite', 'tradable', 'matched', '2026-01-02T01:00:00Z', true),
          ('0195f000-0000-7000-8000-000000000011', 'GL-NK-001', '3', '10', '92NK', 'Số 10 đường Giả Lập', NULL, NULL, 'confirmed',
            'ODT', 200.00, 'sole', 'Giả lập', 'indefinite', 'tradable', 'matched', '2026-01-02T01:00:00Z', true),
          ('0195f000-0000-7000-8000-000000000012', 'GL-NK-002', '7', '20', '92NK', 'Ấp Giả Lập', 'Ấp Giả Lập, xã Cũ Ba', '92L03', 'needs_manual',
            'ODT', 300.00, 'sole', 'Giả lập', 'indefinite', 'tradable', 'matched', '2026-01-02T01:00:00Z', true),
          ('0195f000-0000-7000-8000-000000000013', 'GL-NK-003', '7', '21', '92NK', 'Ấp Giả Lập', 'Ấp Giả Lập, xã Cũ Ba', '92L03', 'auto_matched',
            'ODT', 310.00, 'sole', 'Giả lập', 'indefinite', 'tradable', 'matched', '2026-01-02T01:00:00Z', true);

        INSERT INTO land_parcel.parcel_geometry (parcel_id, geom, centroid, source_srid) VALUES
          ('0195f000-0000-7000-8000-000000000001', ST_Multi(ST_MakeEnvelope(105.7800, 10.0300, 105.7801, 10.0301, 4326)),
            ST_SetSRID(ST_MakePoint(105.78005, 10.03005), 4326), 4326),
          ('0195f000-0000-7000-8000-000000000011', ST_Multi(ST_MakeEnvelope(105.8000, 10.0300, 105.8002, 10.0301, 4326)),
            ST_SetSRID(ST_MakePoint(105.8001, 10.03005), 4326), 4326);

        INSERT INTO land_parcel.certificate (parcel_id, certificate_no, issued_date, status, issued_address_text, issued_admin_unit_code, area_m2, term_type) VALUES
          ('0195f000-0000-7000-8000-000000000001', 'GL-CERT-001', '2015-05-02', 'issued', 'Phường Cũ Một (giả lập)', '92L01', 125.40, 'indefinite');

        INSERT INTO land_parcel.parcel_owner (parcel_id, owner_kind, full_name, national_id_masked, citizen_id, is_primary, match_status) VALUES
          ('0195f000-0000-7000-8000-000000000001', 'citizen', 'Nguyễn Văn Giả Lập', '0920•••••001', '0195f000-0000-7000-8000-0000000000c1', true, 'matched'),
          ('0195f000-0000-7000-8000-000000000011', 'citizen', 'Trần Thị Giả Lập', '0920•••••002', '0195f000-0000-7000-8000-0000000000c2', true, 'matched');

        -- Thửa nhận ảnh dữ liệu iLIS (giả lập).
        INSERT INTO shared.land_parcel (id, parcel_code, ilis_parcel_id, map_sheet_no, parcel_no, admin_unit_code, address_text,
            address_resolution_status, land_type_code, area_m2, area_m2_cadastral, term_type, trade_status, sync_status, is_digitized) VALUES
          ('0195f000-0000-7000-8000-000000000021', 'GL-TA-021', 'GL-ILIS-021', '30', '21', '92TA', 'Số 21 đường Giả Lập', 'confirmed',
            'ODT', 100.00, NULL, 'indefinite', 'tradable', 'syncing', true),
          ('0195f000-0000-7000-8000-000000000022', 'GL-TA-022', 'GL-ILIS-022', '30', '22', '92TA', 'Số 22 đường Giả Lập', 'confirmed',
            'ODT', 110.00, 100.40, 'indefinite', 'tradable', 'matched', true);
        INSERT INTO shared.land_parcel (id, parcel_code, ilis_parcel_id, map_sheet_no, parcel_no, admin_unit_code, address_text,
            address_resolution_status, land_type_code, area_m2, area_m2_cadastral, term_type, trade_status, sync_status, is_digitized,
            synced_at, source_updated_at) VALUES
          ('0195f000-0000-7000-8000-000000000023', 'GL-TA-023', 'GL-ILIS-023', '30', '23', '92TA', 'Số 23 đường Giả Lập', 'confirmed',
            'ODT', 120.00, 120.00, 'indefinite', 'tradable', 'matched', true, '2026-12-05T03:00:00Z', '2026-12-05T02:00:00Z'),
          ('0195f000-0000-7000-8000-000000000024', 'GL-TA-024', 'GL-ILIS-024', '30', '24', '92TA', 'Số 24 đường Giả Lập', 'confirmed',
            'ODT', 100.40, 100.40, 'indefinite', 'tradable', 'matched', true, '2026-12-05T03:00:00Z', '2026-12-05T02:00:00Z'),
          ('0195f000-0000-7000-8000-000000000025', 'GL-TA-025', 'GL-ILIS-025', '30', '25', '92TA', 'Số 25 đường Giả Lập', 'confirmed',
            'ODT', 100.40, 100.40, 'indefinite', 'tradable', 'matched', true, '2026-12-05T03:00:00Z', '2026-12-05T02:00:00Z'),
          ('0195f000-0000-7000-8000-000000000026', 'GL-TA-026', 'GL-ILIS-026', '30', '26', '92TA', 'Số 26 đường Giả Lập', 'confirmed',
            'ODT', 100.40, 100.40, 'indefinite', 'tradable', 'matched', true, '2026-12-05T03:00:00Z', '2026-12-05T02:00:00Z');
        INSERT INTO land_parcel.certificate (parcel_id, certificate_no, issued_date, status, ilis_certificate_id) VALUES
          ('0195f000-0000-7000-8000-000000000025', 'GL-CERT-025-CU', '2014-01-02', 'issued', 'GL-ILIS-CERT-25-CU'),
          ('0195f000-0000-7000-8000-000000000025', 'GL-CERT-025-KHAC', '2010-01-02', 'issued', NULL);
        INSERT INTO land_parcel.parcel_owner (parcel_id, owner_kind, full_name, national_id_hash, national_id_masked, is_primary, match_status) VALUES
          ('0195f000-0000-7000-8000-000000000021', 'citizen', 'Lê Văn Cũ Giả Lập', decode('1111111111111111111111111111111111111111111111111111111111111111', 'hex'), '0920•••••021', true, 'matched'),
          ('0195f000-0000-7000-8000-000000000022', 'citizen', 'Phạm Thị Giả Lập', decode('3333333333333333333333333333333333333333333333333333333333333333', 'hex'), '0920•••••022', true, 'matched');
        INSERT INTO land_parcel.parcel_restriction (parcel_id, document_no, restriction_type, issuing_authority, effective_from, status, source, entered_by, scanned_document_key) VALUES
          ('0195f000-0000-7000-8000-000000000021', 'GL-ILIS-OLD-1', 'mortgage', 'Ngân hàng Giả Lập', '2024-01-01', 'active', 'ilis_sync', NULL, NULL),
          ('0195f000-0000-7000-8000-000000000021', 'GL-TOA-1', 'court_order', 'Toà án Giả Lập', '2024-02-01', 'expired', 'court_manual',
            '0195f000-0000-7000-8000-0000000000a3', 'scan/gia-lap.pdf');

        -- Văn bản ngăn chặn (giả lập): thửa mới, mục chờ rà từ iLIS, mục quá hạn, mục của phường khác.
        INSERT INTO shared.land_parcel (id, parcel_code, map_sheet_no, parcel_no, admin_unit_code, address_text,
            address_resolution_status, land_type_code, area_m2, term_type, trade_status, trade_status_reason, sync_status,
            is_digitized, planning_affected_area_m2) VALUES
          ('0195f000-0000-7000-8000-000000000031', 'GL-TA-031', '40', '31', '92TA', 'Số 31 đường Giả Lập', 'confirmed',
            'ODT', 150.00, 'indefinite', 'tradable', NULL, 'matched', true, 12.50),
          ('0195f000-0000-7000-8000-000000000032', 'GL-TA-032', '40', '32', '92TA', 'Số 32 đường Giả Lập', 'confirmed',
            'ODT', 150.00, 'indefinite', 'restricted', 'Đang bị ngăn chặn (giả lập)', 'matched', true, NULL),
          ('0195f000-0000-7000-8000-000000000033', 'GL-TA-033', '40', '33', '92TA', 'Số 33 đường Giả Lập', 'confirmed',
            'ODT', 150.00, 'indefinite', 'restricted', 'Đang bị ngăn chặn (giả lập)', 'matched', true, NULL),
          ('0195f000-0000-7000-8000-000000000034', 'GL-TA-034', '40', '34', '92TA', 'Số 34 đường Giả Lập', 'confirmed',
            'ODT', 150.00, 'indefinite', 'restricted', 'Đang bị ngăn chặn (giả lập)', 'matched', true, NULL),
          ('0195f000-0000-7000-8000-000000000041', 'GL-NK-041', '41', '41', '92NK', 'Số 41 đường Giả Lập', 'confirmed',
            'ODT', 150.00, 'indefinite', 'restricted', 'Đang bị ngăn chặn (giả lập)', 'matched', true, NULL);
        INSERT INTO land_parcel.parcel_restriction (id, parcel_id, document_no, restriction_type, issuing_authority, effective_from,
            effective_to, status, impact, source, entered_by, scanned_document_key) VALUES
          ('0195f000-0000-7000-8000-0000000000d2', '0195f000-0000-7000-8000-000000000032', 'GL-ILIS-KB-32', 'seizure',
            'Cơ quan thi hành án Giả Lập', '2025-01-01', NULL, 'pending_review', 'block_all', 'ilis_sync', NULL, NULL),
          ('0195f000-0000-7000-8000-0000000000d3', '0195f000-0000-7000-8000-000000000033', 'GL-TOA-33', 'court_order',
            'Toà án Giả Lập', '2025-01-01', '2026-01-01', 'active', 'block_all', 'court_manual',
            '0195f000-0000-7000-8000-0000000000a3', 'scan/gia-lap-33.pdf'),
          ('0195f000-0000-7000-8000-0000000000d4', '0195f000-0000-7000-8000-000000000041', 'GL-TOA-41', 'court_order',
            'Toà án Giả Lập', '2025-01-01', NULL, 'active', 'block_all', 'court_manual',
            '0195f000-0000-7000-8000-0000000000a3', 'scan/gia-lap-41.pdf'),
          ('0195f000-0000-7000-8000-0000000000d5', '0195f000-0000-7000-8000-000000000034', 'GL-NGAN-HANG-34/KY', 'mortgage',
            'Ngân hàng Giả Lập', '2025-01-01', NULL, 'active', 'block_all', 'bank_manual',
            '0195f000-0000-7000-8000-0000000000a3', 'scan/gia-lap-34.pdf');

        INSERT INTO land_parcel.sync_error_queue (id, endpoint_code, error_code, error_message, parcel_id) VALUES
          ('0195f000-0000-7000-8000-0000000000e1', 'ilis', 'e_mismatch_owner', 'Lệch chủ sử dụng (giả lập)', '0195f000-0000-7000-8000-000000000002'),
          ('0195f000-0000-7000-8000-0000000000e2', 'ilis', 'e_area_diff', 'Lệch diện tích (giả lập)', '0195f000-0000-7000-8000-000000000003');

        -- Thửa đã bị khoá do lệch iLIS, lỗi đã được cán bộ quyết định ở integration-gateway (giả lập).
        INSERT INTO shared.land_parcel (id, parcel_code, ilis_parcel_id, map_sheet_no, parcel_no, admin_unit_code, address_text,
            legacy_address_text, legacy_admin_unit_code, address_resolution_status, land_type_code, area_m2, area_m2_cadastral,
            term_type, trade_status, trade_status_reason, sync_status, is_digitized) VALUES
          ('0195f000-0000-7000-8000-000000000051', 'GL-TA-051', 'GL-ILIS-051', '50', '51', '92TA', 'Số 51 đường Giả Lập', NULL, NULL,
            'confirmed', 'ODT', 100.00, 100.00, 'indefinite', 'locked', 'Tạm khoá (giả lập)', 'mismatched_owner', true),
          ('0195f000-0000-7000-8000-000000000052', 'GL-TA-052', 'GL-ILIS-052', '50', '52', '92TA', 'Số 52 đường Giả Lập', NULL, NULL,
            'confirmed', 'ODT', 100.00, 100.00, 'indefinite', 'locked', 'Tạm khoá (giả lập)', 'mismatched_area', true),
          ('0195f000-0000-7000-8000-000000000053', 'GL-NK-053', 'GL-ILIS-053', '50', '53', '92NK', 'Ấp Giả Lập', 'Ấp Giả Lập, xã Cũ Ba',
            '92L03', 'needs_manual', 'ODT', 100.00, 100.00, 'indefinite', 'locked', 'Tạm khoá (giả lập)', 'mismatched_address', true),
          ('0195f000-0000-7000-8000-000000000054', 'GL-TA-054', 'GL-ILIS-054', '50', '54', '92TA', 'Số 54 đường Giả Lập', NULL, NULL,
            'confirmed', 'ODT', 100.00, 100.00, 'indefinite', 'locked', 'Tạm khoá (giả lập)', 'mismatched_owner', true),
          ('0195f000-0000-7000-8000-000000000055', 'GL-TA-055', 'GL-ILIS-055', '50', '55', '92TA', 'Số 55 đường Giả Lập', NULL, NULL,
            'confirmed', 'ODT', 100.00, 100.00, 'indefinite', 'locked', 'Tạm khoá (giả lập)', 'mismatched_owner', true),
          ('0195f000-0000-7000-8000-000000000056', 'GL-TA-056', NULL, '50', '56', '92TA', 'Số 56 đường Giả Lập', NULL, NULL,
            'confirmed', 'ODT', 100.00, NULL, 'indefinite', 'tradable', NULL, 'matched', true),
          ('0195f000-0000-7000-8000-000000000057', 'GL-TA-057', NULL, '50', '57', '92TA', 'Số 57 đường Giả Lập', NULL, NULL,
            'confirmed', 'ODT', 100.00, NULL, 'indefinite', 'restricted', 'Đang bị ngăn chặn (giả lập)', 'matched', true),
          ('0195f000-0000-7000-8000-000000000058', 'GL-TA-058', 'GL-ILIS-058', '50', '58', '92TA', 'Số 58 đường Giả Lập', NULL, NULL,
            'confirmed', 'ODT', 100.00, 100.00, 'indefinite', 'locked', 'Tạm khoá (giả lập)', 'mismatched_area', true);
        INSERT INTO land_parcel.parcel_owner (parcel_id, owner_kind, full_name, national_id_hash, national_id_masked, is_primary, match_status) VALUES
          ('0195f000-0000-7000-8000-000000000051', 'citizen', 'Ngô Văn Cũ Giả Lập', decode('4444444444444444444444444444444444444444444444444444444444444444', 'hex'), '0920•••••051', true, 'name_mismatch');
        INSERT INTO land_parcel.parcel_owner (parcel_id, owner_kind, full_name, national_id_masked, citizen_id, is_primary, match_status) VALUES
          ('0195f000-0000-7000-8000-000000000056', 'citizen', 'Lê Văn Giả Lập', '0920•••••056', '0195f000-0000-7000-8000-0000000000c3', true, 'matched');
        INSERT INTO land_parcel.parcel_restriction (parcel_id, document_no, restriction_type, issuing_authority, effective_from,
            effective_to, status, impact, source, entered_by, scanned_document_key) VALUES
          ('0195f000-0000-7000-8000-000000000055', 'GL-TOA-55', 'court_order', 'Toà án Giả Lập', '2025-01-01', '2026-01-01', 'expired',
            'block_all', 'court_manual', '0195f000-0000-7000-8000-0000000000a3', 'scan/gia-lap-55.pdf');
        INSERT INTO land_parcel.sync_error_queue (id, endpoint_code, error_code, error_message, parcel_id, external_value, status,
            resolution_action, resolved_by, resolved_at, resolution_note, locked_parcel, admin_unit_code, admin_unit_candidate_codes,
            resolution_audit_log_id) VALUES
          ('0195f000-0000-7000-8000-0000000005e1', 'ilis', 'e_mismatch_owner', 'Lệch chủ (giả lập)', '0195f000-0000-7000-8000-000000000051',
            NULL, 'resolved', 'confirm_external', '0195f000-0000-7000-8000-0000000000a3', now(), 'Giả lập', true, '92TA', '{}', '0195f000-0000-7000-8000-000000000601'),
          ('0195f000-0000-7000-8000-0000000005e2', 'ilis', 'e_area_diff', 'Lệch diện tích (giả lập)', '0195f000-0000-7000-8000-000000000052',
            '{"area_m2":"105.30","certificate_area_m2":"100.00"}', 'resolved', 'confirm_external', '0195f000-0000-7000-8000-0000000000a3', now(),
            'Giả lập', true, '92TA', '{}', '0195f000-0000-7000-8000-000000000602'),
          ('0195f000-0000-7000-8000-0000000005e3', 'ilis', 'e_addr_unresolved', 'Địa chỉ cũ (giả lập)', '0195f000-0000-7000-8000-000000000053',
            NULL, 'resolved', 'select_admin_unit', '0195f000-0000-7000-8000-0000000000a3', now(), 'Giả lập', true, NULL, '{92NK,92PD}', '0195f000-0000-7000-8000-000000000603'),
          ('0195f000-0000-7000-8000-0000000005e4', 'ilis', 'e_mismatch_owner', 'Lệch chủ (giả lập)', '0195f000-0000-7000-8000-000000000054',
            NULL, 'resolved', 'no_action', '0195f000-0000-7000-8000-0000000000a3', now(), 'Giả lập', true, '92TA', '{}', '0195f000-0000-7000-8000-000000000604'),
          ('0195f000-0000-7000-8000-0000000005f4', 'ilis', 'e_area_diff', 'Lệch diện tích (giả lập)', '0195f000-0000-7000-8000-000000000054',
            NULL, 'open', NULL, NULL, NULL, NULL, true, '92TA', '{}', NULL),
          ('0195f000-0000-7000-8000-0000000005e5', 'ilis', 'e_mismatch_owner', 'Lệch chủ (giả lập)', '0195f000-0000-7000-8000-000000000055',
            NULL, 'resolved', 'confirm_platform', '0195f000-0000-7000-8000-0000000000a3', now(), 'Giả lập', true, '92TA', '{}', '0195f000-0000-7000-8000-000000000606'),
          ('0195f000-0000-7000-8000-0000000005e8', 'ilis', 'e_area_diff', 'Lệch diện tích (giả lập)', '0195f000-0000-7000-8000-000000000058',
            NULL, 'resolved', 'no_action', '0195f000-0000-7000-8000-0000000000a3', now(), 'Giả lập', true, '92TA', '{}', '0195f000-0000-7000-8000-000000000607');

        -- Đồng bộ lại một thửa theo yêu cầu cán bộ (giả lập).
        INSERT INTO shared.land_parcel (id, parcel_code, ilis_parcel_id, map_sheet_no, parcel_no, admin_unit_code, address_text,
            address_resolution_status, land_type_code, area_m2, area_m2_cadastral, term_type, trade_status, trade_status_reason, sync_status,
            is_digitized, synced_at, source_updated_at) VALUES
          ('0195f000-0000-7000-8000-000000000061', 'GL-TA-061', 'GL-ILIS-061', '60', '61', '92TA', 'Số 61 đường Giả Lập', 'confirmed',
            'ODT', 100.40, 100.40, 'indefinite', 'tradable', NULL, 'matched', true, '2026-12-05T03:00:00Z', '2026-12-05T02:00:00Z'),
          ('0195f000-0000-7000-8000-000000000062', 'GL-TA-062', 'GL-ILIS-062', '60', '62', '92TA', 'Số 62 đường Giả Lập', 'confirmed',
            'ODT', 100.40, 100.40, 'indefinite', 'tradable', NULL, 'matched', true, '2026-12-05T03:00:00Z', '2026-12-05T02:00:00Z'),
          ('0195f000-0000-7000-8000-000000000063', 'GL-TA-063', 'GL-ILIS-063', '60', '63', '92TA', 'Số 63 đường Giả Lập', 'confirmed',
            'ODT', 100.40, 100.40, 'indefinite', 'locked', 'Tạm khoá (giả lập)', 'mismatched_area', true, '2026-12-05T03:00:00Z', NULL),
          ('0195f000-0000-7000-8000-000000000064', 'GL-TA-064', 'GL-ILIS-UNAVAILABLE', '60', '64', '92TA', 'Số 64 đường Giả Lập', 'confirmed',
            'ODT', 100.40, 100.40, 'indefinite', 'tradable', NULL, 'matched', true, '2026-12-05T03:00:00Z', NULL);
        INSERT INTO land_parcel.certificate (parcel_id, certificate_no, issued_date, status, ilis_certificate_id) VALUES
          ('0195f000-0000-7000-8000-000000000061', 'GL-CERT-061', '2014-01-02', 'issued', 'GL-ILIS-CERT-61'),
          ('0195f000-0000-7000-8000-000000000062', 'GL-CERT-062', '2014-01-02', 'issued', 'GL-ILIS-CERT-62');
        INSERT INTO land_parcel.parcel_owner (parcel_id, owner_kind, full_name, national_id_hash, national_id_masked, is_primary, match_status) VALUES
          ('0195f000-0000-7000-8000-000000000061', 'citizen', 'Võ Thị Giả Lập', decode('5555555555555555555555555555555555555555555555555555555555555555', 'hex'), '0920•••••061', true, 'matched'),
          ('0195f000-0000-7000-8000-000000000062', 'citizen', 'Đặng Văn Giả Lập', decode('6666666666666666666666666666666666666666666666666666666666666666', 'hex'), '0920•••••062', true, 'matched');
        """;
}
