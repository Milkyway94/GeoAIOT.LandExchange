# notification-service (task T2.4). Chạy từ services-go/notification/.
# GOTOOLCHAIN=local: dùng đúng Go đã cài (1.25), không tự tải toolchain khác.
export GOTOOLCHAIN := local

GOLANGCI_LINT_IMAGE ?= golangci/golangci-lint:v2.6.2
REPO_ROOT := $(abspath $(CURDIR)/../..)
GOMODCACHE ?= $(shell go env GOMODCACHE)
IMAGE ?= gddd/notification-service:dev

.PHONY: build vet test test-integration fmt-check lint docker

build:
	go build ./...

vet:
	go vet ./...
	go vet -tags integration ./...

test:
	go test -race ./...

# Cần Docker: testcontainers-go dựng PostgreSQL 16 + PostGIS (nạp db/nap-thu.sh), RabbitMQ 4.1,
# Redis 7, Kafka, mailpit; giả lập Zalo, SMS dựng từ infra/mocks. Mọi container dọn sau test. Hạn 40 phút
# cho máy tải nặng (T4.29).
test-integration:
	go test -race -tags integration -count=1 -timeout 40m ./...

fmt-check:
	@out="$$(gofmt -l .)"; if [ -n "$$out" ]; then echo "$$out"; exit 1; fi

# Gắn cả gốc kho vì go.mod trỏ replace sang ../../libs/go.
lint:
	docker run --rm -e GOTOOLCHAIN=local -v "$(REPO_ROOT)":/src -v "$(GOMODCACHE)":/go/pkg/mod \
		-w /src/services-go/notification $(GOLANGCI_LINT_IMAGE) golangci-lint run --build-tags integration ./...

docker:
	docker build -f Dockerfile -t $(IMAGE) $(REPO_ROOT)
