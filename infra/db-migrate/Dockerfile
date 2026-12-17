# Ảnh gddd/db-migrate (task T4.19, T4.8-MIGRATION-TOOL): db/ cùng công cụ nạp gddd-migrate.sh, SQL geo-tile, băm SCRAM
# và DỮ LIỆU GIẢ LẬP (chỉ nạp khi GDDD_SEED_DEV_DATA=true; chart db-migrate chặn ngoài dev). Một ảnh dùng chung cho
# mọi bản triển khai (docs/02 mục 6.4 bước 4). Không chứa bí mật: mật khẩu lấy từ biến môi trường lúc chạy.
# CẦN CHỐT: T4.8-MIGRATION-TOOL (đề xuất của tài liệu: công cụ tự viết, lý do ở gddd-migrate.sh).
# Dựng từ gốc kho: docker build -f infra/db-migrate/Dockerfile -t gddd/db-migrate:dev .
FROM alpine:3.20
# psql 16 cùng bản chính với máy chủ postgis/postgis:16-3.4; perl cho pg-scram.pl (Digest::SHA, MIME::Base64 là mô-đun lõi).
RUN apk add --no-cache bash coreutils perl postgresql16-client \
 && addgroup -S -g 65532 nonroot && adduser -S -D -H -u 65532 -G nonroot nonroot
COPY --chmod=0444 db/ /opt/gddd/db/
COPY --chmod=0444 infra/geo-tile/sql/ /opt/gddd/geo-tile/sql/
COPY --chmod=0444 infra/compose/gia-lap/du-lieu-gia-lap.sql /opt/gddd/seed/du-lieu-gia-lap.sql
COPY --chmod=0444 infra/compose/scripts/pg-scram.pl /opt/gddd/bin/pg-scram.pl
COPY --chmod=0555 infra/db-migrate/gddd-migrate.sh /opt/gddd/bin/gddd-migrate.sh
# Thư mục cần quyền đi qua (0444 của COPY áp cả thư mục).
RUN find /opt/gddd -type d -exec chmod 0555 {} +
ENV HOME=/tmp
USER 65532:65532
ENTRYPOINT ["/opt/gddd/bin/gddd-migrate.sh"]
