-- gddd-edge: việc biên của API Gateway sàn (task T1.9), gắn ở global_rules của cả hai cụm.
--
-- 1. Băm địa chỉ IP người gọi (docs/04 mục 1.7: khoá đếm của khách là băm của IP; mục 1.9:
--    nhật ký truy cập ghi băm của IP). Kết quả đặt vào biến nginx $gddd_ip_hash; limit-count
--    đếm theo biến này, access_log in biến này, không in $remote_addr.
-- 2. Header bảo mật cho mọi phản hồi. Ngoại lệ (task T2.1b): phản hồi do chính Keycloak trả
--    (tuyến có upstream nằm trong conf.browser_page_upstreams) giữ Content-Security-Policy và
--    X-Frame-Options của Keycloak, và trang lỗi HTML của Keycloak không bị đổi sang vỏ lỗi JSON.
--    CSP "default-src 'none'" của API chặn CSS, JS, ảnh QR TOTP của trang đăng nhập; Keycloak tự
--    gửi CSP theo browserSecurityHeaders của realm, và cố ý không gửi frame-ancestors,
--    X-Frame-Options cho login-status-iframe.html (ứng dụng web nhúng từ nguồn khác). Phản hồi
--    Keycloak không có CSP (tài nguyên tĩnh /resources/*, chuyển hướng 30x) thì gateway gắn bản
--    chỉ cấm nhúng từ nguồn khác, không chặn tài nguyên con. Header khác giữ như mọi tuyến.
-- 3. Lỗi do chính gateway sinh (401, 403, 404, 429, 5xx không tới được service) đổi sang vỏ
--    lỗi ErrorEnvelope của contracts/openapi/common.yaml; 429 kèm Retry-After (docs/04 mục 1.7).
--    Phản hồi lỗi JSON của service giữ nguyên, gateway không sửa.
--
-- 4. Địa chỉ người gọi gửi cho upstream (task T2.17): X-Forwarded-For, X-Real-IP do lõi APISIX đặt bằng
--    địa chỉ kết nối tới gateway ($remote_addr), giá trị client gửi bị bỏ (config.yaml không khai
--    apisix.trusted_addresses, real_ip_from chỉ 127.0.0.1). Plugin này bỏ thêm header Forwarded (RFC 7239)
--    của client để upstream đọc header đó cũng không bị giả IP.
--    X-Forwarded-Host, X-Forwarded-Port lấy từ header Host (giữ cổng client đã gọi) thay cho mặc định của
--    APISIX ($host không cổng, $server_port là cổng nghe 9080 trong container): Keycloak đọc header proxy
--    (KC_HOSTNAME_BACKCHANNEL_DYNAMIC) dựng token_endpoint, jwks_uri theo các giá trị này. Host vốn được
--    chuyển nguyên cho upstream (pass_host mặc định) nên không mở thêm đường giả mạo nào.
--    Tuyến web (web_page_upstreams, T2.23): X-Forwarded-Host = Host nguyên dạng host:port, X-Forwarded-Proto = scheme
--    của kết nối tới gateway (hoặc scheme proxy ghi ở GATEWAY_EXTERNAL_SCHEME_HEADER khi gateway đứng sau proxy kết thúc
--    TLS); giá trị client gửi luôn bị ghi đè (web dựng chuyển hướng, kiểm cùng nguồn theo hai header này,
--    web/src/lib/publicOrigin.ts).
-- 5. Mã tuyến đã khớp đặt vào biến nginx $gddd_route_id cho nhật ký truy cập (task T2.18); "-" khi không tuyến
--    nào khớp. make gateway-route-test đọc biến này để phân biệt 404 của gateway với phản hồi của service.
--
-- 6. Trang của cổng web (task T2.23, V2 lần 4 L11): gateway là ingress cùng nguồn của citizen-web, admin-web
--    (upstream nằm trong conf.web_page_upstreams). Phản hồi của web mang CSP conf.web_csp (thay CSP API
--    "default-src 'none'", vốn chặn JS, CSS của trang) và X-Frame-Options DENY; trang lỗi HTML của web (404
--    trang không tồn tại) giữ nguyên, không đổi sang vỏ lỗi JSON. Lỗi do gateway sinh trên tuyến web (web chưa
--    chạy: 502, 503) vẫn là vỏ lỗi JSON với CSP của API.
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

-- Gateway đứng sau proxy kết thúc TLS (nginx) thì scheme kết nối tới gateway là http. Biến
-- GATEWAY_EXTERNAL_SCHEME_HEADER khai tên header mà proxy ghi đè bằng scheme trình duyệt gọi vào
-- (proxy_set_header X-Forwarded-Proto $scheme), khi đó dùng giá trị http/https của header ấy.
-- Rỗng (mặc định, máy phát triển) thì dùng scheme kết nối tới gateway như cũ.
local external_scheme_var = nil
local original_scheme_var = nil
do
    local header = os_getenv("GATEWAY_EXTERNAL_SCHEME_HEADER") or ""
    if header ~= "" then
        local normalized = header:lower():gsub("-", "_")
        external_scheme_var = "http_" .. normalized
        -- Lõi APISIX (init.lua handle_x_forwarded_headers) ghi giá trị client gửi của X-Forwarded-Proto gốc vào
        -- ctx.var.original_x_forwarded_proto rồi ghi đè header theo scheme kết nối; đọc bản gốc để lấy scheme proxy ghi.
        original_scheme_var = "original_" .. normalized
    end
end

local function request_scheme(ctx)
    if external_scheme_var then
        local value = ctx.var[original_scheme_var] or ctx.var[external_scheme_var]
        if value == "https" or value == "http" then
            return value
        end
    end
    return ngx.var.scheme
end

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
    ["Referrer-Policy"] = "no-referrer",
    ["Cross-Origin-Opener-Policy"] = "same-origin",
}

-- Tuyến API và lỗi do gateway sinh: chặn mọi tài nguyên, cấm nhúng.
local API_CSP = "default-src 'none'; frame-ancestors 'none'"
local API_FRAME_OPTIONS = "DENY"
-- Phản hồi của Keycloak không kèm CSP (tài nguyên tĩnh): chỉ cấm nhúng từ nguồn khác. Keycloak dùng
-- iframe cùng nguồn (login-status-iframe, kiểm cookie bên thứ ba) nên không đặt 'none'/DENY.
local UPSTREAM_FALLBACK_CSP = "frame-ancestors 'self'; object-src 'none'"
local UPSTREAM_FALLBACK_FRAME_OPTIONS = "SAMEORIGIN"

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
        -- upstream_id phục vụ trang trình duyệt (Keycloak): CSP, X-Frame-Options và trang lỗi
        -- HTML do upstream quyết.
        browser_page_upstreams = {
            type = "array",
            items = { type = "string", minLength = 1 },
            uniqueItems = true,
            default = {},
        },
        -- upstream_id phục vụ trang của cổng web (Next.js): CSP lấy từ web_csp, trang lỗi HTML do upstream quyết.
        web_page_upstreams = {
            type = "array",
            items = { type = "string", minLength = 1 },
            uniqueItems = true,
            default = {},
        },
        web_csp = { type = "string", minLength = 1 },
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
    local ok, err = core.schema.check(schema, conf)
    if not ok then
        return false, err
    end
    if #conf.web_page_upstreams > 0 and not conf.web_csp then
        return false, "web_page_upstreams cần web_csp"
    end
    return true
end

local function hash_ip(ip)
    local sha = resty_sha256:new()
    sha:update(ip_hash_salt)
    sha:update("|")
    sha:update(ip or "")
    -- 128 bit đầu là đủ để phân biệt người gọi, không đảo ngược được khi có muối.
    return resty_str.to_hex(sha:final()):sub(1, 32)
end

-- Host hợp lệ: tên miền hoặc IPv4 (chữ, số, '.', '-'), hoặc IPv6 trong ngoặc vuông; cổng tuỳ chọn.
local function split_host_port(value)
    if not value then
        return nil
    end
    local host, port = value:match("^([%w%.%-]+):(%d+)$")
    if not host then
        host, port = value:match("^(%[[%x:%.]+%]):(%d+)$")
    end
    if host then
        return host, port
    end
    if value:match("^[%w%.%-]+$") or value:match("^%[[%x:%.]+%]$") then
        return value, nil
    end
    return nil
end

-- web_page: X-Forwarded-Host giữ cả cổng (host:port như trình duyệt gọi). Web (web/src/lib/publicOrigin.ts, T2.13f)
-- chỉ đọc X-Forwarded-Host, X-Forwarded-Proto rồi Host để dựng chuyển hướng, kiểm cùng nguồn, cờ Secure; Keycloak thì
-- đọc cổng từ X-Forwarded-Port nên giữ host không cổng như cũ. Mọi trường hợp đều GHI ĐÈ giá trị client gửi.
local function set_forwarded_host(ctx, web_page)
    local scheme = request_scheme(ctx)
    local host, port = split_host_port(ngx.var.http_host)
    if not host then
        -- Host sai dạng: không chuyển tiếp X-Forwarded-Host, X-Forwarded-Port nào của client.
        core.request.set_header(ctx, "X-Forwarded-Host", nil)
        core.request.set_header(ctx, "X-Forwarded-Port", nil)
        ctx.var.http_x_forwarded_host = nil
        ctx.var.http_x_forwarded_port = nil
        return
    end
    port = port or (scheme == "https" and "443" or "80")
    local forwarded_host = web_page and ngx.var.http_host or host
    core.request.set_header(ctx, "X-Forwarded-Host", forwarded_host)
    core.request.set_header(ctx, "X-Forwarded-Port", port)
    core.request.set_header(ctx, "X-Forwarded-Proto", scheme)
    -- Lõi APISIX chép http_x_forwarded_* sang biến upstream sau pha rewrite (set_upstream_x_forwarded_headers).
    ctx.var.http_x_forwarded_host = forwarded_host
    ctx.var.http_x_forwarded_port = port
    ctx.var.http_x_forwarded_proto = scheme
end

local function matched_upstream_in(list, ctx)
    local route = ctx.matched_route
    local upstream_id = route and route.value and route.value.upstream_id
    if not upstream_id then
        return false
    end
    for _, id in ipairs(list) do
        if id == upstream_id then
            return true
        end
    end
    return false
end

function _M.rewrite(conf, ctx)
    -- Gateway là proxy đầu tiên do sàn kiểm soát: Forwarded từ client không có giá trị tin cậy.
    core.request.set_header(ctx, "Forwarded", nil)
    set_forwarded_host(ctx, matched_upstream_in(conf.web_page_upstreams, ctx))
    ngx.var.gddd_ip_hash = hash_ip(ngx.var.remote_addr)
    ngx.var.gddd_path = ngx.var.uri
    -- Tuyến đã khớp cho nhật ký truy cập (T2.18). Không khớp tuyến nào thì giữ "-" (gateway trả 404).
    local route = ctx.matched_route
    if route and route.value and route.value.id then
        ngx.var.gddd_route_id = tostring(route.value.id)
    end
end

local function is_json(content_type)
    return content_type ~= nil and str_find(content_type, "json", 1, true) ~= nil
end

local function utc_iso8601()
    return os.date("!%Y-%m-%dT%H:%M:%SZ", ngx.time())
end

-- CSP và X-Frame-Options. Phản hồi gateway sinh hoặc thay bằng vỏ lỗi JSON dùng bản của API.
local function set_frame_policy(keep_upstream, web_csp)
    if web_csp then
        core.response.set_header("Content-Security-Policy", web_csp)
        core.response.set_header("X-Frame-Options", API_FRAME_OPTIONS)
        return
    end
    if keep_upstream then
        -- Keycloak gửi CSP thì giữ nguyên cả cặp (kể cả khi cố ý không có X-Frame-Options).
        if not ngx.header["Content-Security-Policy"] then
            core.response.set_header("Content-Security-Policy", UPSTREAM_FALLBACK_CSP)
            core.response.set_header("X-Frame-Options", UPSTREAM_FALLBACK_FRAME_OPTIONS)
        end
        return
    end
    core.response.set_header("Content-Security-Policy", API_CSP)
    core.response.set_header("X-Frame-Options", API_FRAME_OPTIONS)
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
    local upstream_status = ngx.var.upstream_status
    local from_gateway = upstream_status == nil or upstream_status == ""
    -- Lỗi do gateway sinh, hoặc lỗi không phải JSON (trang lỗi mặc định, lỗi thô của
    -- pg_tileserv có thể chứa chi tiết SQL): đổi sang vỏ lỗi chuẩn.
    -- Trang Keycloak (kể cả trang lỗi HTML) do upstream trả thì giữ nguyên.
    local browser_page = not from_gateway and matched_upstream_in(conf.browser_page_upstreams, ctx)
    local web_page = not from_gateway and matched_upstream_in(conf.web_page_upstreams, ctx)
    local replace_with_envelope = status >= 400 and not browser_page and not web_page
        and (from_gateway or not is_json(ngx.header["Content-Type"]))
    set_frame_policy(browser_page, web_page and conf.web_csp or nil)
    if not replace_with_envelope then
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
