# Lệnh máy phát triển. Mọi mục tiêu chỉ chạm hạ tầng cục bộ trong Docker và giả lập
# infra/mocks/; không mục tiêu nào gọi hệ thống thật.

SHELL := /bin/bash
COMPOSE_FILE := infra/compose/docker-compose.yml
# Cổng máy chủ đọc từ .env nếu có; không có thì dùng mặc định trong docker-compose.yml.
ENV_FILE := $(if $(wildcard .env),--env-file .env,)
COMPOSE := docker compose -f $(COMPOSE_FILE) $(ENV_FILE)
WAIT_TIMEOUT ?= 300
INIT_SERVICES := db-init kafka-init rabbitmq-init
LONG_RUNNING := postgres redis elasticsearch kafka rabbitmq minio clickhouse keycloak ilis-mock
ILIS_MOCK_DIR := infra/mocks/ilis
GO_IMAGE := golang:1.25-alpine
PY_IMAGE := python:3.12-alpine

.PHONY: help up down down-v ps logs db-reset mocks-test config gen-events gen-events-check

help:
	@echo "make up               dựng hạ tầng máy phát triển, chờ mọi healthcheck"
	@echo "make down             dừng, giữ volume"
	@echo "make down-v           dừng và xoá volume của dự án (docker compose down -v)"
	@echo "make ps               trạng thái dịch vụ"
	@echo "make logs [S=<dv>]    theo dõi nhật ký"
	@echo "make db-reset         xoá volume PostgreSQL và nạp lại lược đồ db/"
	@echo "make mocks-test       chạy test tự động của giả lập iLIS"
	@echo "make config           kiểm docker-compose.yml"
	@echo "make gen-events       sinh lại topic Kafka và definitions RabbitMQ từ contracts/events/"

config:
	$(COMPOSE) config -q

# Hai bước: "up --wait" coi container chạy một lần đã thoát là lỗi, nên dịch vụ chạy lâu chờ
# healthcheck trước, rồi ba dịch vụ *-init chạy tới khi thoát; init nào lỗi thì make lỗi.
up:
	$(COMPOSE) up -d --build --wait --wait-timeout $(WAIT_TIMEOUT) $(LONG_RUNNING)
	$(COMPOSE) up --no-color --abort-on-container-failure $(INIT_SERVICES)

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
	docker volume rm -f landexchange-dev_pg-data
	$(COMPOSE) up -d --wait --wait-timeout $(WAIT_TIMEOUT) postgres
	$(COMPOSE) up --exit-code-from db-init db-init

mocks-test:
	@if command -v go >/dev/null 2>&1; then \
	  cd $(ILIS_MOCK_DIR) && go vet ./... && go test -race -count=1 -cover ./...; \
	else \
	  docker run --rm -v "$(CURDIR)/$(ILIS_MOCK_DIR):/src:ro" -w /src -e GOFLAGS=-buildvcs=false \
	    -e GOCACHE=/tmp/gocache $(GO_IMAGE) sh -c 'go vet ./... && go test -count=1 -cover ./...'; \
	fi

gen-events:
	@if python3 -c 'import yaml' 2>/dev/null; then \
	  python3 -I infra/compose/scripts/sinh-cau-hinh-su-kien.py; \
	else \
	  docker run --rm -u "$$(id -u):$$(id -g)" -e HOME=/tmp -v "$(CURDIR):/repo" -w /repo $(PY_IMAGE) \
	    sh -c 'pip install -q --user pyyaml >/dev/null && python3 -I infra/compose/scripts/sinh-cau-hinh-su-kien.py'; \
	fi

gen-events-check:
	python3 -I infra/compose/scripts/sinh-cau-hinh-su-kien.py --check
