// Danh mục loại giấy tờ giả lập, chép theo dữ liệu khởi tạo bảng document_type (db/document/migrations/V001__init.sql).
// Giới hạn tệp là mặc định của cột (10 MB; PDF, JPG, PNG). Dùng chung cho GET /document-types và GET /admin/document-types.
import type { components } from "@/api/generated/document-service";

type DocumentType = components["schemas"]["DocumentType"];

const MIME = ["application/pdf", "image/jpeg", "image/png"];

export const MOCK_DOCUMENT_TYPES: readonly DocumentType[] = [
  { code: "certificate_scan", name: "Giấy chứng nhận quyền sử dụng đất (bản scan)", applies_to_case_types: [], is_required: true, requires_digital_signature: false, requires_notarization: false, max_file_size_mb: 10, allowed_mime_types: MIME, sort_order: 10, is_active: true },
  { code: "change_registration_form", name: "Đơn đề nghị đăng ký biến động", applies_to_case_types: [], is_required: true, requires_digital_signature: true, requires_notarization: false, max_file_size_mb: 10, allowed_mime_types: MIME, sort_order: 20, is_active: true },
  { code: "cadastral_extract", name: "Trích lục bản đồ địa chính", applies_to_case_types: [], is_required: true, requires_digital_signature: true, requires_notarization: false, max_file_size_mb: 10, allowed_mime_types: MIME, sort_order: 30, is_active: true },
  { code: "marital_status_cert", name: "Giấy xác nhận tình trạng hôn nhân", applies_to_case_types: ["transfer", "gift"], is_required: true, requires_digital_signature: true, requires_notarization: false, max_file_size_mb: 10, allowed_mime_types: MIME, sort_order: 40, is_active: true },
  { code: "delegation_deed", name: "Văn bản uỷ quyền đã công chứng", applies_to_case_types: [], is_required: false, requires_digital_signature: true, requires_notarization: true, max_file_size_mb: 10, allowed_mime_types: MIME, sort_order: 50, is_active: true },
  { code: "notarized_contract", name: "Hợp đồng đã công chứng", applies_to_case_types: ["transfer", "gift", "mortgage", "lease"], is_required: false, requires_digital_signature: true, requires_notarization: true, max_file_size_mb: 10, allowed_mime_types: MIME, sort_order: 60, is_active: true },
  { code: "mortgage_release", name: "Văn bản giải chấp", applies_to_case_types: ["transfer", "gift"], is_required: false, requires_digital_signature: true, requires_notarization: false, max_file_size_mb: 10, allowed_mime_types: MIME, sort_order: 70, is_active: true },
  { code: "inheritance_document", name: "Văn bản phân chia di sản thừa kế", applies_to_case_types: ["inheritance"], is_required: true, requires_digital_signature: true, requires_notarization: true, max_file_size_mb: 10, allowed_mime_types: MIME, sort_order: 80, is_active: true },
  { code: "death_certificate", name: "Giấy chứng tử của người để lại di sản", applies_to_case_types: ["inheritance"], is_required: true, requires_digital_signature: false, requires_notarization: false, max_file_size_mb: 10, allowed_mime_types: MIME, sort_order: 90, is_active: true },
  { code: "partial_area_sketch", name: "Bản vẽ hoặc trích đo phần diện tích thế chấp, cho thuê", applies_to_case_types: ["mortgage", "lease"], is_required: false, requires_digital_signature: false, requires_notarization: false, max_file_size_mb: 10, allowed_mime_types: MIME, sort_order: 100, is_active: true },
];
