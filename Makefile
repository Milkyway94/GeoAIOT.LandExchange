# Lệnh máy phát triển. Mọi mục tiêu chỉ chạm hạ tầng cục bộ trong Docker và giả lập
# infra/mocks/; không mục tiêu nào gọi hệ thống thật.

SHELL := /bin/bash
COMPOSE_FILE := infra/compose/docker-compose.yml
# Cổng máy chủ đọc từ .env nếu có; không có thì dùng mặc định trong docker-compose.yml.
ENV_FILE := $(if $(wildcard .env),--env-file .env,)
# Đổi tên dự án Compose (ví dụ chạy song song nhiều worktree): make up COMPOSE_PROJECT=ten-khac.
COMPOSE_PROJECT ?= landexchange-dev
COMPOSE := docker compose -p $(COMPOSE_PROJECT) -f $(COMPOSE_FILE) $(ENV_FILE)
WAIT_TIMEOUT ?= 300
# Dịch vụ init theo đợt (dấu phẩy: cùng đợt). geo-tile-init, dev-seed cần db-init xong.
INIT_PHASES := db-init,kafka-init,rabbitmq-init geo-tile-init,dev-seed
RUN_INIT := COMPOSE="$(COMPOSE)" INIT_TIMEOUT=$(WAIT_TIMEOUT) bash infra/compose/scripts/chay-init.sh
LONG_RUNNING := postgres redis elasticsearch kafka rabbitmq minio clickhouse keycloak vneid-mock ilis-mock
# Cần CSDL đã nạp và geo-tile-init xong: dựng sau bước init.
EDGE_SERVICES := pg-tileserv gateway-public gateway-admin
ILIS_MOCK_DIR := infra/mocks/ilis
VNEID_MOCK_DIR := infra/mocks/vneid
GO_IMAGE := golang:1.25-alpine
PY_IMAGE := python:3.12-alpine

.PHONY: help up down down-v ps logs db-reset geo-tile-reload gateway-reload mocks-test config \
	gen-events gen-events-check keycloak-reset keycloak-test gateway-test

help:
	@echo "make up               dựng hạ tầng máy phát triển, chờ mọi healthcheck"
	@echo "make down             dừng, giữ volume"
	@echo "make down-v           dừng và xoá volume của dự án (docker compose down -v)"
	@echo "make ps               trạng thái dịch vụ"
	@echo "make logs [S=<dv>]    theo dõi nhật ký"
	@echo "make db-reset         xoá volume PostgreSQL và nạp lại lược đồ db/"
	@echo "make geo-tile-reload  nạp lại hàm MVT (infra/geo-tile/sql), khởi động lại pg-tileserv"
	@echo "make gateway-reload   khởi động lại hai cụm gateway sau khi sửa infra/gateway"
	@echo "make mocks-test       chạy test tự động của giả lập iLIS và VNeID"
	@echo "make keycloak-reset   xoá dữ liệu Keycloak, nạp lại realm từ infra/keycloak/realms"
	@echo "make gateway-test     kiểm header bảo mật hai cụm gateway (CSP API, CSP của Keycloak)"
	@echo "make keycloak-test    kiểm realm trên hạ tầng đang chạy (đăng nhập VNeID giả lập, OTP cán bộ)"
	@echo "make config           kiểm docker-compose.yml"
	@echo "make gen-events       sinh lại topic Kafka và definitions RabbitMQ từ contracts/events/"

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

mocks-test:
	@for d in $(ILIS_MOCK_DIR) $(VNEID_MOCK_DIR); do \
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
