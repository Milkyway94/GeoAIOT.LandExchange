-- docs/03 mục 14.3: không cột nào của bảng báo cáo chứa số định danh, điện thoại, thư điện tử, địa chỉ, họ tên.
SELECT table, name
FROM system.columns
WHERE database = '{{ target.schema }}'
  AND match(name, '(national_id|phone|email|address|full_name|citizen_id|party_id|treasury_account|client_ip)')
