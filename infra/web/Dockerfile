# syntax=docker/dockerfile:1
# Hai đơn vị triển khai của web/ (docs/02 dòng 960, đề xuất của tài liệu): citizen-web và admin-web, cùng mã nguồn,
# chọn bằng build arg PORTAL (web/package.json: build:citizen, build:admin; next.config.mjs: output standalone,
# distDir .next-<PORTAL>). Task T2.23 (V2 lần 4, L11).
#
# Ngữ cảnh build là web/ (docker-compose.yml: context ../../web, dockerfile ../infra/web/Dockerfile):
#   docker build -f infra/web/Dockerfile --build-arg PORTAL=citizen -t gddd/citizen-web web
# Dockerfile.dockerignore cạnh tệp này (BuildKit đọc tự động) bỏ node_modules, bản build cũ.
#
# Một ảnh cho mọi bản triển khai (task T4.20, docs/02 mục 6.4, M-22): không nhúng giá trị phụ thuộc tên miền lúc build.
# URL công khai của bản triển khai là biến môi trường LÚC CHẠY (web/src/lib/runtimeConfig.ts), đặt bằng
# `docker run -e`, environment của compose hoặc env của chart infra/helm/charts/web:
#   TILE_URL                mẫu URL gốc tile vector qua gateway công khai (citizen-web); trống thì tile giả lập rỗng
#   ADMIN_PORTAL_URL        URL tuyệt đối cổng quản trị cho liên kết ở /dang-nhap (citizen-web); trống thì ẩn liên kết
#   OFFICER_OIDC_ISSUER     issuer realm cán bộ (admin-web); trống thì báo chưa cấu hình
#   OFFICER_OIDC_CLIENT_ID  client công khai realm cán bộ (admin-web); trống thì officer-portal
#   MAP_STYLE_URL           style lớp nền bản đồ; trống thì nền xám trơn
# Không biến nào là bí mật. Chỉ còn PORTAL là build arg: nó chọn đơn vị triển khai (citizen-web hay admin-web), không
# phụ thuộc bản triển khai. KHÔNG khai NEXT_PUBLIC_API_BASE_URL: web/src/api/client.ts mặc định "/api/v1" cùng nguồn
# (gateway là ingress, docs/07 mục 6.1).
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
