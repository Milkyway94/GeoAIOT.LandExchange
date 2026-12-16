// Giá trị địa phương cho kiểm thử và chụp ảnh (task T4.27): bản triển khai can-tho ở môi trường phát triển, cùng giá trị với
// khối citizen-web/admin-web của infra/compose/docker-compose.yml. Mã nguồn web/src không viết cứng giá trị nào trong số này.
// Tổng đài, địa chỉ để trống: chưa chốt (CẦN CHỐT: CC-111, FOOTER-ADDR). Mã tỉnh cũ: CẦN CHỐT: T4.7-LEGACY-PROVINCE-CODE.
export const CAN_THO_DEV_ENV: Readonly<Record<string, string>> = {
  LOCALITY_NAME: "TP. Cần Thơ",
  REGISTRY_OFFICE_NAME: "Văn phòng Đăng ký đất đai TP. Cần Thơ",
  SUPPORT_HOTLINE: "",
  SUPPORT_ADDRESS: "",
  LEGACY_PROVINCES: "92:TP Cần Thơ,93:Tỉnh Hậu Giang,94:Tỉnh Sóc Trăng",
  MAP_INITIAL_VIEW: "105.78,10.03,11",
  MAP_INITIAL_BOUNDS: "105.3,9.5,106.2,10.35",
};
