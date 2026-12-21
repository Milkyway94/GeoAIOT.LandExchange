# Lệnh máy phát triển. Mọi mục tiêu chỉ chạm hạ tầng cục bộ trong Docker và giả lập
# infra/mocks/; không mục tiêu nào gọi hệ thống thật.

SHELL := /bin/bash
COMPOSE_FILE := infra/compose/docker-compose.yml
# Nội suy biến trong docker-compose.yml: .env.example rồi .env (nếu có) đè. Cổng máy chủ có mặc định trong
# docker-compose.yml; bí mật của service Go hồ sơ v2 chỉ có qua đây (T2.12).
ENV_FILE := --env-file .env.example $(if $(wildcard .env),--env-file .env,) $(if $(wildcard .env.dev),--env-file .env.dev,)
# Đổi tên dự án Compose (ví dụ chạy song song nhiều worktree): make up COMPOSE_PROJECT=ten-khac.
COMPOSE_PROJECT ?= landexchange-dev
COMPOSE := docker compose -p $(COMPOSE_PROJECT) -f $(COMPOSE_FILE) $(ENV_FILE)
WAIT_TIMEOUT ?= 300
# Dịch vụ init theo đợt (dấu phẩy: cùng đợt). geo-tile-init, dev-seed cần db-init xong.
# minio-init (T2.12): bucket của document-service, land-parcel-service.
INIT_PHASES := db-init,kafka-init,rabbitmq-init,minio-init geo-tile-init,dev-seed
RUN_INIT := COMPOSE="$(COMPOSE)" INIT_TIMEOUT=$(WAIT_TIMEOUT) bash infra/compose/scripts/chay-init.sh
LONG_RUNNING := postgres redis elasticsearch kafka rabbitmq minio clickhouse keycloak vneid-mock ilis-mock
# Cần CSDL đã nạp và geo-tile-init xong: dựng sau bước init.
EDGE_SERVICES := pg-tileserv gateway-public gateway-admin
ILIS_MOCK_DIR := infra/mocks/ilis
VNEID_MOCK_DIR := infra/mocks/vneid
TREASURY_MOCK_DIR := infra/mocks/treasury
CA_MOCK_DIR := infra/mocks/ca
# Giả lập Cổng thanh toán DVCQG, Thuế, công chứng (task T3.1).
PAYMENT_MOCK_DIR := infra/mocks/payment-gateway
TAX_MOCK_DIR := infra/mocks/tax
NOTARY_MOCK_DIR := infra/mocks/notary
GO_IMAGE := golang:1.25-alpine
PY_IMAGE := python:3.12-alpine
# Hồ sơ "v2" (task T2.12): tám service đã có mã nguồn, giả lập CA, TSA, Kho bạc (T2.15), SMS, Zalo, hộp thư mailpit.
COMPOSE_V2 := $(COMPOSE) --profile v2
V2_MOCKS := ca-mock tsa-mock treasury-mock sms-mock zalo-mock mailpit payment-gateway-mock tax-mock notary-mock
# Cổng web (T2.23): citizen-web, admin-web build từ Dockerfile của repo GeoAIOT.LandExchange.Frontend (FRONTEND_DIR), sau gateway.
V2_WEB := citizen-web admin-web
# Init của hồ sơ v2: trust-init (gốc CA, TSA) và reporting-init (database ClickHouse reporting, T4.25 V4 lần 1 L1).
# Chạy trước V2_SERVICES vì service dựng với --no-deps, depends_on service_completed_successfully không có hiệu lực.
V2_INIT := trust-init,reporting-init
V2_SERVICES := identity-service land-parcel-service transaction-service pricing-service document-service \
	blockchain-service notification-service integration-gateway reporting-service

.PHONY: help up down down-v ps logs db-reset geo-tile-reload gateway-reload mocks-test config \
	gen-events gen-events-check keycloak-reset keycloak-test gateway-test gateway-route-test \
	up-v2 up-web down-v2 smoke-v2 web-smoke mocks-fmt-check check gateway-route-check seed-templates-dev \
	workflows-check ensure-besu-net

help:
	@echo "make up               dựng hạ tầng máy phát triển, chờ mọi healthcheck"
	@echo "make down             dừng, giữ volume"
	@echo "make down-v           dừng và xoá volume của dự án (docker compose down -v)"
	@echo "make ps               trạng thái dịch vụ"
	@echo "make logs [S=<dv>]    theo dõi nhật ký"
	@echo "make db-reset         xoá volume PostgreSQL và nạp lại lược đồ db/"
	@echo "make geo-tile-reload  nạp lại hàm MVT (infra/geo-tile/sql), khởi động lại pg-tileserv"
	@echo "make gateway-reload   khởi động lại hai cụm gateway sau khi sửa infra/gateway"
	@echo "make mocks-fmt-check  gofmt -l mọi giả lập infra/mocks (rỗng mới đạt)"
	@echo "make workflows-check  kiểm tĩnh YAML và cấu trúc job của .github/workflows"
	@echo "make check            mocks-fmt-check, config, workflows-check, gen-events-check, gateway-route-check"
	@echo "make gateway-route-check  kiểm tĩnh tuyến hai cụm APISIX so với docs/04 bảng 1.9 và contracts/openapi"
	@echo "make seed-templates-dev  CHỈ cụm dev: soạn (GL 02) rồi phát hành (GL 04, qua API) mẫu thông báo khởi tạo"
	@echo "make mocks-test       chạy test tự động của giả lập iLIS, VNeID, Kho bạc, CA, Cổng thanh toán, Thuế, công chứng"
	@echo "make keycloak-reset   xoá dữ liệu Keycloak, nạp lại realm từ infra/keycloak/realms"
	@echo "make gateway-test     kiểm header bảo mật hai cụm gateway (CSP API, CSP của Keycloak)"
	@echo "make gateway-route-test  kiểm mọi đường dẫn contracts/openapi khớp đúng tuyến, đúng service trên APISIX thật (hồ sơ v2)"
	@echo "make keycloak-test    kiểm realm trên hạ tầng đang chạy (đăng nhập VNeID giả lập, OTP cán bộ)"
	@echo "make config           kiểm docker-compose.yml"
	@echo "make up-v2            make up, bảo đảm mạng ngoài Besu tồn tại, rồi dựng thêm service nghiệp vụ, giả lập và cổng web (hồ sơ v2), chờ healthcheck"
	@echo "make up-web           build lại và dựng lại riêng citizen-web, admin-web (từ repo GeoAIOT.LandExchange.Frontend cạnh repo này)"
	@echo "make web-smoke        kiểm cổng web qua hai gateway (trang, /_next/static, API cùng nguồn, /admin không có ở cụm công khai)"
	@echo "make smoke-v2         kiểm khói trên hạ tầng v2 đang chạy (healthz, token cán bộ, /admin, mã xác minh)"
	@echo "make besu-<việc>      mạng thử Besu tách riêng (infra/besu): keygen, up, health, drill, backup, down, reset; xem make besu-help"
	@echo "make down-v2          dừng hồ sơ v2 và xoá volume của dự án"
	@echo "make gen-events       sinh lại topic Kafka và definitions RabbitMQ từ contracts/events/"
	@echo "make db-migrate-image dựng ảnh gddd/db-migrate (infra/db-migrate, T4.19) thẻ DB_MIGRATE_TAG (mặc định dev)"
	@echo "make db-migrate-test  kiểm ảnh db-migrate trên PostgreSQL thật: nạp đủ, chạy lại không làm gì, tệp mới, checksum đổi"

config:
	$(COMPOSE) config -q

# Ba bước: "up --wait" coi container chạy một lần đã thoát là lỗi, nên dịch vụ chạy lâu chờ
# healthcheck trước, rồi các dịch vụ init chạy tới khi thoát (init nào lỗi thì make lỗi), cuối cùng
# pg_tileserv và hai gateway (--no-deps: không chạy lại init) chờ healthcheck.
# Bước init không dùng "compose up" gắn đầu ra: lệnh đó treo vô hạn khi dockerd mất sự kiện thoát
# của container lúc máy tải nặng (T2.1b); chay-init.sh hỏi trạng thái có hạn chờ WAIT_TIMEOUT.
up:
	$(COMPOSE) up -d --build --wait --wait-timeout $(WAIT_TIMEOUT) $(LONG_RUNNING)
	$(RUN_INIT) $(INIT_PHASES)
	$(COMPOSE) up -d --no-deps --wait --wait-timeout $(WAIT_TIMEOUT) $(EDGE_SERVICES)

# Mạng ngoài gddd-besu-net thuộc dự án Compose Besu riêng (infra/besu, project gddd-besu), nhưng hồ sơ v2 gắn
# blockchain-service vào nên máy mới chưa chạy make besu-up vẫn phải dựng up-v2 được. Chỉ tạo mạng bridge đúng
# dải/nhãn của infra/besu nếu thiếu (không dựng node Besu); nhãn Compose để make besu-up sau dùng lại mạng này.
BESU_SUBNET ?= 10.77.26.0/24
ensure-besu-net:
	@docker network inspect gddd-besu-net >/dev/null 2>&1 || \
	  docker network create --driver bridge --subnet $(BESU_SUBNET) \
	    --label com.docker.compose.project=gddd-besu \
	    --label com.docker.compose.network=besu \
	    gddd-besu-net >/dev/null
	@test -d infra/compose/secrets || install -d -m 755 infra/compose/secrets

# Service nghiệp vụ dựng sau hạ tầng và init (CSDL đã nạp, tài khoản svc_* đã có mật khẩu).
# Gateway khởi động lại để phân giải lại tên upstream vừa có.
up-v2: up ensure-besu-net
	$(COMPOSE_V2) up -d --build --no-deps --wait --wait-timeout $(WAIT_TIMEOUT) $(V2_MOCKS)
	COMPOSE="$(COMPOSE_V2)" INIT_TIMEOUT=$(WAIT_TIMEOUT) bash infra/compose/scripts/chay-init.sh $(V2_INIT)
	$(COMPOSE_V2) up -d --build --no-deps --wait --wait-timeout $(WAIT_TIMEOUT) $(V2_SERVICES)
	$(COMPOSE_V2) up -d --build --no-deps --wait --wait-timeout $(WAIT_TIMEOUT) $(V2_WEB)
	$(MAKE) --no-print-directory seed-templates-dev COMPOSE_PROJECT=$(COMPOSE_PROJECT) WAIT_TIMEOUT=$(WAIT_TIMEOUT)

# Mẫu thông báo khởi tạo cho cụm MÁY PHÁT TRIỂN (T4.25, V4 lần 1 G-02): -seed-templates soạn bản nháp (người soạn
# GL 02 của dev seed), rồi GL 04 phát hành qua API thật của gateway quản trị (luật hai người giữ nguyên, có nhật ký
# kiểm toán). Script từ chối chạy nếu notification-service không ở GDDD_ENV=dev. Chạy lại không đổi gì.
seed-templates-dev:
	COMPOSE="$(COMPOSE_V2)" python3 -I infra/compose/scripts/nap-mau-thong-bao.py

up-web:
	$(COMPOSE_V2) up -d --build --no-deps --force-recreate --wait --wait-timeout $(WAIT_TIMEOUT) $(V2_WEB)

web-smoke:
	python3 -I infra/compose/scripts/web-smoke.py

smoke-v2:
	COMPOSE="$(COMPOSE_V2)" python3 -I infra/compose/scripts/smoke-v2.py

down-v2:
	$(COMPOSE_V2) down -v

down:
	$(COMPOSE) down

# "make down -v" là cờ -v (version) của chính make, không truyền tới compose; dùng down-v.
down-v:
	$(COMPOSE) down -v

ps:
	$(COMPOSE) ps -a --format 'table {{.Service}}\t{{.Status}}\t{{.Ports}}'

logs:
	$(COMPOSE) logs -f --tail=200 $(S)

# Xoá riêng volume PostgreSQL của dự án này rồi nạp lại lược đồ.
db-reset:
	$(COMPOSE) rm -s -f postgres db-init
	docker volume rm -f $(COMPOSE_PROJECT)_pg-data
	$(COMPOSE) up -d --wait --wait-timeout $(WAIT_TIMEOUT) postgres
	$(RUN_INIT) db-init geo-tile-init,dev-seed
	$(COMPOSE) restart pg-tileserv

geo-tile-reload:
	$(RUN_INIT) geo-tile-init
	$(COMPOSE) restart pg-tileserv

gateway-reload:
	$(COMPOSE) up -d --no-deps --force-recreate --wait --wait-timeout $(WAIT_TIMEOUT) gateway-public gateway-admin

# V3 G-01 (T3.13): gofmt -l trên toàn bộ infra/mocks; có tệp lệch thì liệt kê và thoát 1.
mocks-fmt-check:
	@if command -v gofmt >/dev/null 2>&1; then out=$$(gofmt -l infra/mocks); \
	else out=$$(docker run --rm -v "$(CURDIR)/infra/mocks:/src:ro" -w /src $(GO_IMAGE) gofmt -l .); fi; \
	if [ -n "$$out" ]; then echo "gofmt lệch:"; echo "$$out"; exit 1; fi; echo "gofmt infra/mocks: sạch"

# Kiểm tĩnh không cần cụm: định dạng mã giả lập, docker-compose.yml, workflow, cấu hình sự kiện khớp hợp đồng.
check: mocks-fmt-check config workflows-check gen-events-check gateway-route-check

# T4.36: kiểm tĩnh mọi workflow .github/workflows (YAML và cấu trúc job). Cần PyYAML; máy thiếu thì chạy Docker.
workflows-check:
	@if python3 -c 'import yaml' 2>/dev/null; then \
	  python3 -I infra/ci/kiem-tra-workflow.py; \
	else \
	  docker run --rm -e HOME=/tmp -v "$(CURDIR):/repo:ro" -w /repo $(PY_IMAGE) \
	    sh -c 'pip install -q pyyaml >/dev/null && python3 -I infra/ci/kiem-tra-workflow.py'; \
	fi

# T4.25 (V4 lần 1 L2): tuyến hai cụm APISIX so với docs/04 bảng 1.9 và contracts/openapi, không cần cụm chạy.
gateway-route-check:
	python3 -I infra/gateway/tests/kiem-tra-tuyen-tinh.py

mocks-test: mocks-fmt-check
	@for d in $(ILIS_MOCK_DIR) $(VNEID_MOCK_DIR) $(TREASURY_MOCK_DIR) $(CA_MOCK_DIR) \
	  $(PAYMENT_MOCK_DIR) $(TAX_MOCK_DIR) $(NOTARY_MOCK_DIR); do \
	  echo "== $$d"; \
	  if command -v go >/dev/null 2>&1; then \
	    (cd $$d && go vet ./... && go test -race -count=1 -cover ./...) || exit 1; \
	  else \
	    docker run --rm -v "$(CURDIR)/$$d:/src:ro" -w /src -e GOFLAGS=-buildvcs=false \
	      -e GOCACHE=/tmp/gocache $(GO_IMAGE) sh -c 'go vet ./... && go test -count=1 -cover ./...' || exit 1; \
	  fi; \
	done

# Realm chỉ nạp khi chưa có trong volume (--import-realm): sửa infra/keycloak/realms thì chạy mục này.
# Realm nạp lại có khoá ký mới: khởi động lại hai gateway để bỏ JWKS đã nhớ (nếu gateway đang chạy).
keycloak-reset:
	$(COMPOSE) rm -s -f keycloak
	docker volume rm -f $(COMPOSE_PROJECT)_keycloak-data
	$(COMPOSE) up -d --no-deps --wait --wait-timeout $(WAIT_TIMEOUT) keycloak
	$(COMPOSE) restart gateway-public gateway-admin

# Kiểm realm trên hạ tầng đang chạy (make up trước). Đọc cổng và bí mật DEV từ .env.example rồi .env.
gateway-test:
	bash infra/gateway/tests/kiem-thu-header.sh

# Gửi yêu cầu thật tới hai gateway cho mọi đường dẫn + phương thức của contracts/openapi, đối chiếu nhật ký truy cập
# (route_id, upstream_addr). Chạy sau make up-v2; cần PyYAML (T2.18).
gateway-route-test:
	COMPOSE="$(COMPOSE_V2)" python3 -I infra/gateway/tests/kiem-thu-tuyen.py

keycloak-test:
	python3 -I infra/keycloak/tests/kiem-thu-realm.py

gen-events:
	@if python3 -c 'import yaml' 2>/dev/null; then \
	  python3 -I infra/compose/scripts/sinh-cau-hinh-su-kien.py; \
	else \
	  docker run --rm -u "$$(id -u):$$(id -g)" -e HOME=/tmp -v "$(CURDIR):/repo" -w /repo $(PY_IMAGE) \
	    sh -c 'pip install -q --user pyyaml >/dev/null && python3 -I infra/compose/scripts/sinh-cau-hinh-su-kien.py'; \
	fi

gen-events-check:
	python3 -I infra/compose/scripts/sinh-cau-hinh-su-kien.py --check

# Mạng thử Hyperledger Besu (T5.2): dự án Compose riêng trong infra/besu, không thuộc make up / up-v2.
# Ảnh di chuyển lược đồ (T4.19, CẦN CHỐT: T4.8-MIGRATION-TOOL). Ngữ cảnh dựng là gốc kho, lọc bằng
# infra/db-migrate/Dockerfile.dockerignore. db-migrate-test tự dựng ảnh riêng rồi xoá sau khi kiểm.
DB_MIGRATE_TAG ?= dev
.PHONY: db-migrate-image db-migrate-test
db-migrate-image:
	docker build -f infra/db-migrate/Dockerfile -t gddd/db-migrate:$(DB_MIGRATE_TAG) .

db-migrate-test:
	bash infra/db-migrate/kiem-thu.sh

BESU_TARGETS := besu-help besu-config besu-keygen besu-up besu-down besu-reset besu-health besu-drill besu-backup besu-xoa-khoa
.PHONY: $(BESU_TARGETS)
$(BESU_TARGETS):
	@$(MAKE) --no-print-directory -C infra/besu $(patsubst besu-%,%,$@)
