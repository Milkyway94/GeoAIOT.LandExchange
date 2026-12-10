-- gddd-edge: việc biên của API Gateway sàn (task T1.9), gắn ở global_rules của cả hai cụm.
--
-- 1. Băm địa chỉ IP người gọi (docs/04 mục 1.7: khoá đếm của khách là băm của IP; mục 1.9:
--    nhật ký truy cập ghi băm của IP). Kết quả đặt vào biến nginx $gddd_ip_hash; limit-count
--    đếm theo biến này, access_log in biến này, không in $remote_addr.
-- 2. Header bảo mật cho mọi phản hồi.
-- 3. Lỗi do chính gateway sinh (401, 403, 404, 429, 5xx không tới được service) đổi sang vỏ
--    lỗi ErrorEnvelope của contracts/openapi/common.yaml; 429 kèm Retry-After (docs/04 mục 1.7).
--    Phản hồi lỗi JSON của service giữ nguyên, gateway không sửa.
--
-- Không đọc mã quyền, không đọc phạm vi dữ liệu (docs/04 QT-GW1).

local core = require("apisix.core")
local resty_sha256 = require("resty.sha256")
local resty_str = require("resty.string")

local ngx = ngx
local os_getenv = os.getenv
local str_find = string.find

local plugin_name = "gddd-edge"

-- Muối băm IP đọc một lần khi worker nạp module. Biến phải khai trong nginx_config.envs.
local ip_hash_salt = os_getenv("GATEWAY_IP_HASH_SALT") or ""

-- Mã lỗi theo docs/04 mục 1.5. Mã nào gateway không phân biệt được thì INTERNAL_ERROR (QT-ER3).
local ERRORS = {
    [400] = { "VALIDATION_FAILED", "Yêu cầu không hợp lệ." },
    [401] = { "AUTH_REQUIRED", "Chưa đăng nhập hoặc phiên đăng nhập đã hết hạn." },
    [403] = { "IP_NOT_ALLOWED", "Địa chỉ truy cập không thuộc dải mạng cơ quan." },
    [404] = { "NOT_FOUND", "Không tìm thấy đường dẫn." },
    [405] = { "VALIDATION_FAILED", "Phương thức không được hỗ trợ cho đường dẫn này." },
    [413] = { "VALIDATION_FAILED", "Dữ liệu gửi lên vượt kích thước cho phép." },
    [429] = { "RATE_LIMITED", "Vượt giới hạn tần suất. Vui lòng thử lại sau." },
}
local FALLBACK_ERROR = { "INTERNAL_ERROR", "Dịch vụ tạm thời không phản hồi. Vui lòng thử lại sau." }

local SECURITY_HEADERS = {
    ["X-Content-Type-Options"] = "nosniff",
    ["X-Frame-Options"] = "DENY",
    ["Referrer-Policy"] = "no-referrer",
    ["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'",
    ["Cross-Origin-Opener-Policy"] = "same-origin",
}

local UPSTREAM_CORS_HEADERS = {
    "Access-Control-Allow-Origin",
    "Access-Control-Allow-Credentials",
    "Access-Control-Allow-Methods",
    "Access-Control-Allow-Headers",
    "Access-Control-Expose-Headers",
    "Access-Control-Max-Age",
}

local schema = {
    type = "object",
    properties = {
        -- Máy phát triển không có TLS; bật ở môi trường có TLS kết thúc tại gateway.
        hsts = { type = "boolean", default = false },
    },
}

local _M = {
    version = 0.1,
    -- Sau request-id (12015) để có X-Request-Id; trước mọi plugin xác thực và đếm.
    priority = 12013,
    name = plugin_name,
    schema = schema,
}

function _M.check_schema(conf)
    return core.schema.check(schema, conf)
end

local function hash_ip(ip)
    local sha = resty_sha256:new()
    sha:update(ip_hash_salt)
    sha:update("|")
    sha:update(ip or "")
    -- 128 bit đầu là đủ để phân biệt người gọi, không đảo ngược được khi có muối.
    return resty_str.to_hex(sha:final()):sub(1, 32)
end

function _M.rewrite(conf, ctx)
    ngx.var.gddd_ip_hash = hash_ip(ngx.var.remote_addr)
    ngx.var.gddd_path = ngx.var.uri
end

local function is_json(content_type)
    return content_type ~= nil and str_find(content_type, "json", 1, true) ~= nil
end

local function utc_iso8601()
    return os.date("!%Y-%m-%dT%H:%M:%SZ", ngx.time())
end

function _M.header_filter(conf, ctx)
    -- Không lộ tên sản phẩm gateway.
    ngx.header["Server"] = nil
    -- CORS chỉ do plugin cors của gateway quyết (chạy sau plugin này). Bỏ header CORS của
    -- upstream: pg_tileserv mặc định trả Access-Control-Allow-Origin: *.
    for _, name in ipairs(UPSTREAM_CORS_HEADERS) do
        ngx.header[name] = nil
    end
    for name, value in pairs(SECURITY_HEADERS) do
        core.response.set_header(name, value)
    end
    if conf.hsts then
        core.response.set_header("Strict-Transport-Security", "max-age=31536000; includeSubDomains")
    end

    local status = ngx.status
    if status < 400 then
        return
    end
    local upstream_status = ngx.var.upstream_status
    local from_gateway = upstream_status == nil or upstream_status == ""
    -- Lỗi do gateway sinh, hoặc lỗi không phải JSON (trang lỗi mặc định, lỗi thô của
    -- pg_tileserv có thể chứa chi tiết SQL): đổi sang vỏ lỗi chuẩn.
    if not from_gateway and is_json(ngx.header["Content-Type"]) then
        return
    end

    local err = ERRORS[status] or FALLBACK_ERROR
    if status == 403 and not from_gateway then
        err = { "PERMISSION_DENIED", "Không có quyền thực hiện thao tác này." }
    end
    local request_id = ngx.header["X-Request-Id"] or ngx.var.http_x_request_id or ""
    ctx.gddd_error_body = core.json.encode({
        error = {
            code = err[1],
            message = err[2],
            request_id = request_id,
            occurred_at = utc_iso8601(),
        },
    })

    if status == 429 then
        local reset = tonumber(ngx.header["X-RateLimit-Reset"])
        core.response.set_header("Retry-After", reset and math.max(reset, 1) or 60)
    end
    core.response.clear_header_as_body_modified()
    core.response.set_header("Content-Type", "application/json; charset=utf-8")
    core.response.set_header("Cache-Control", "no-store")
end

function _M.body_filter(conf, ctx)
    local body = ctx.gddd_error_body
    if not body then
        return
    end
    if not ctx.gddd_error_sent then
        ngx.arg[1] = body
        ctx.gddd_error_sent = true
    else
        ngx.arg[1] = ""
    end
end

return _M
