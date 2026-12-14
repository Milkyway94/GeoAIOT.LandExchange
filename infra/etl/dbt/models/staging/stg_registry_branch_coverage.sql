-- identity.registry_branch_coverage: chi nhánh phụ trách từng phường, xã theo thời gian.
SELECT
  toUUIDOrNull({{ cdc_str('branch_id') }}) AS branch_id,
  assumeNotNull({{ cdc_str('admin_unit_code') }}) AS admin_unit_code,
  {{ cdc_date('valid_from') }} AS valid_from,
  {{ cdc_date('valid_to') }} AS valid_to
FROM {{ cdc_latest('gddd.identity.registry_branch_coverage', ['branch_id', 'admin_unit_code', 'valid_from']) }}
