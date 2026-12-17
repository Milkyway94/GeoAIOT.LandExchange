# blockchain-service (task T2.3). Chạy từ services-go/blockchain/.
# GOTOOLCHAIN=local: dùng đúng Go đã cài (1.25), không tự tải toolchain khác.
export GOTOOLCHAIN := local

GOLANGCI_LINT_IMAGE ?= golangci/golangci-lint:v2.6.2
REPO_ROOT := $(abspath $(CURDIR)/../..)
GOMODCACHE ?= $(shell go env GOMODCACHE)
IMAGE ?= gddd/blockchain-service:dev

.PHONY: build vet test test-integration test-besu abigen abigen-check besu-deploy fmt-check lint docker

build:
	go build ./...

vet:
	go vet ./...
	go vet -tags integration ./...

test:
	go test -race ./...

# Cần Docker: testcontainers-go dựng PostgreSQL 16 + PostGIS (nạp db/nap-thu.sh) và Kafka; giả
# lập TSA dựng từ infra/mocks/tsa. Mọi container dọn sau test. Hạn 40 phút: máy tải nặng thì dựng
# container và TRUNCATE (fsync) chậm, cả gói internal/itest quá hạn mặc định 10 phút của go test (T4.29).
test-integration:
	go test -race -tags integration -count=1 -timeout 40m ./...

# Thêm kiểm thử với mạng thử Besu thật (T5.3): cần `make besu-keygen && make besu-up` ở gốc kho trước.
test-besu:
	GDDD_ITEST_BESU=1 go test -race -tags integration -count=1 -timeout 30m -run 'TestBesu' ./internal/itest/

# Binding Go của AnchorRegistry sinh bằng abigen (go-ethereum, phiên bản theo go.mod).
abigen:
	bash scripts/sinh-abigen.sh

abigen-check:
	bash scripts/sinh-abigen.sh --check

# Deploy AnchorRegistry lên mạng thử infra/besu (khoá quan-tri làm initialAdmin, ghi-moc làm
# initialWriter); in GDDD_BESU_CONTRACT_ADDRESS.
BESU_INFO ?= $(REPO_ROOT)/infra/besu/generated/thong-tin-mang.env
besu-deploy:
	@set -a; . "$(BESU_INFO)"; set +a; go run ./cmd/besu-deploy -rpc "$$BESU_RPC_URL" -chain-id "$$BESU_CHAIN_ID" \
		-admin-key-file "$$BESU_ADMIN_KEY_FILE" -writer-key-file "$$BESU_SIGNER_KEY_FILE" \
		-runtime-bin "$(REPO_ROOT)/contracts/solidity/abi/AnchorRegistry.bin-runtime"

fmt-check:
	@out="$$(gofmt -l .)"; if [ -n "$$out" ]; then echo "$$out"; exit 1; fi

# Gắn cả gốc kho vì go.mod trỏ replace sang ../../libs/go.
lint:
	docker run --rm -e GOTOOLCHAIN=local -v "$(REPO_ROOT)":/src -v "$(GOMODCACHE)":/go/pkg/mod \
		-w /src/services-go/blockchain $(GOLANGCI_LINT_IMAGE) golangci-lint run --build-tags integration ./...

docker:
	docker build -f Dockerfile -t $(IMAGE) $(REPO_ROOT)
