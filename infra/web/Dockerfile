# syntax=docker/dockerfile:1
# Hai đơn vị triển khai của web/ (docs/02 dòng 960, đề xuất của tài liệu): citizen-web và admin-web, cùng mã nguồn,
# chọn bằng build arg PORTAL (web/package.json: build:citizen, build:admin; next.config.mjs: output standalone,
# distDir .next-<PORTAL>). Task T2.23 (V2 lần 4, L11).
#
# Ngữ cảnh build là web/ (docker-compose.yml: context ../../web, dockerfile ../infra/web/Dockerfile):
#   docker build -f infra/web/Dockerfile --build-arg PORTAL=citizen -t gddd/citizen-web web
# Dockerfile.dockerignore cạnh tệp này (BuildKit đọc tự động) bỏ node_modules, bản build cũ.
#
# Biến NEXT_PUBLIC_* được Next.js nhúng vào mã trình duyệt lúc build, nên truyền bằng build arg. Không biến nào là
# bí mật. KHÔNG khai NEXT_PUBLIC_API_BASE_URL: web/src/api/client.ts mặc định "/api/v1" cùng nguồn (gateway là
# ingress, docs/07 mục 6.1); đặt chuỗi rỗng sẽ làm hỏng đường dẫn gốc API.
#
# Node theo web/package.json "engines": ">=22" (web/ không có .nvmrc); pnpm theo "packageManager" qua corepack.

ARG NODE_IMAGE=node:22-alpine

FROM ${NODE_IMAGE} AS deps
WORKDIR /app
ENV NEXT_TELEMETRY_DISABLED=1 \
    COREPACK_ENABLE_DOWNLOAD_PROMPT=0
RUN corepack enable
COPY package.json pnpm-lock.yaml ./
RUN pnpm install --frozen-lockfile

FROM deps AS build
# citizen hoặc admin (next.config.mjs từ chối giá trị khác).
ARG PORTAL
# Issuer realm cán bộ sau gateway quản trị (web/src/features/admin/auth/oidc.ts), chỉ admin-web dùng.
ARG NEXT_PUBLIC_OFFICER_OIDC_ISSUER=""
# Mẫu URL tile vector (web/src/features/public/map/mapConfig.ts): URL tuyệt đối của gateway công khai, vì MapLibre
# tải tile trong worker. Để trống thì bản đồ dùng tile giả lập rỗng.
ARG NEXT_PUBLIC_TILE_URL=""
# Liên kết "cổng quản trị nội bộ" ở trang /dang-nhap của citizen-web (web/src/features/login/adminPortalLink.ts,
# task T2.13g): URL tuyệt đối http(s) của cổng quản trị. Để trống thì bản build citizen-web ẩn liên kết.
ARG NEXT_PUBLIC_ADMIN_PORTAL_URL=""
COPY . .
RUN case "$PORTAL" in citizen|admin) ;; *) echo "PORTAL phải là citizen hoặc admin, nhận: '$PORTAL'" >&2; exit 1 ;; esac \
 && pnpm "build:$PORTAL"

FROM ${NODE_IMAGE} AS runtime
ARG PORTAL
WORKDIR /app
ENV NODE_ENV=production \
    NEXT_TELEMETRY_DISABLED=1 \
    HOSTNAME=0.0.0.0 \
    PORT=3000
# Tệp của ứng dụng thuộc root, chỉ đọc với người chạy; riêng thư mục cache của Next.js cho người chạy ghi.
COPY --from=build /app/.next-${PORTAL}/standalone ./
COPY --from=build /app/.next-${PORTAL}/static ./.next-${PORTAL}/static
COPY --from=build /app/public ./public
RUN mkdir -p ".next-${PORTAL}/cache" && chown node:node ".next-${PORTAL}/cache"
EXPOSE 3000
# Người dùng không đặc quyền có sẵn trong ảnh node.
USER node
CMD ["node", "server.js"]
