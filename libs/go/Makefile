# Building blocks Go (task T1.3). Chạy từ libs/go/.
# GOTOOLCHAIN=local: dùng đúng Go đã cài (1.25), không tự tải toolchain khác.
export GOTOOLCHAIN := local

GOLANGCI_LINT_IMAGE ?= golangci/golangci-lint:v2.6.2

.PHONY: build vet test test-integration fmt-check gen gen-check lint

build:
	go build ./...

vet:
	go vet ./...
	go vet -tags integration ./...

test:
	go test -race ./...

# Cần Docker: testcontainers-go dựng Kafka, RabbitMQ, Redis với cổng ngẫu nhiên và dọn sau test.
test-integration:
	go test -race -tags integration -count=1 ./...

fmt-check:
	@out="$$(gofmt -l .)"; if [ -n "$$out" ]; then echo "$$out"; exit 1; fi

# Sinh lại gen/proto từ contracts/proto (plugin cục bộ, không dùng plugin remote buf.build).
gen:
	./scripts/gen-proto.sh

# CI: mã sinh đã commit phải khớp contracts/proto.
gen-check:
	./scripts/gen-proto.sh --check

lint:
	docker run --rm -v "$(CURDIR)":/src -w /src $(GOLANGCI_LINT_IMAGE) golangci-lint run ./...
