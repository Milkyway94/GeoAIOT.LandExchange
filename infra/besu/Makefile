# Mạng thử Hyperledger Besu (task T5.2). Gọi từ gốc kho: make besu-up, hoặc tại đây: make -C infra/besu up.
# Tách hẳn khỏi infra/compose (make up / up-v2): dự án Compose riêng gddd-besu, mạng riêng gddd-besu-net.

SHELL := /bin/bash
ENV_FILE := --env-file .env.example $(if $(wildcard .env),--env-file .env,)
include .env.example
-include .env
COMPOSE := docker compose -p $(BESU_COMPOSE_PROJECT) -f docker-compose.yml $(ENV_FILE)
GIAM_SAT ?=
PROFILE := $(if $(filter co,$(GIAM_SAT)),--profile giam-sat,)

.PHONY: help config keygen up down reset health drill backup xoa-khoa

help:
	@echo "make besu-keygen               sinh khoá 4 validator, boot node, tài khoản ký ghi mốc và genesis vào generated/ (ngoài git)"
	@echo "make besu-up [GIAM_SAT=co]     dựng 4 validator + boot node (kèm Prometheus nếu GIAM_SAT=co), chờ healthy"
	@echo "make besu-health               kiểm sức khoẻ: 4 validator, block tăng, độ lệch, cổng"
	@echo "make besu-drill                diễn tập tắt 1 rồi 2 validator, bật lại"
	@echo "make besu-backup NODE=<node>   sao lưu dữ liệu một node (dừng node đó trong lúc nén)"
	@echo "make besu-down                 dừng, giữ dữ liệu chuỗi"
	@echo "make besu-reset                dừng và xoá dữ liệu chuỗi (giữ khoá)"
	@echo "make besu-xoa-khoa XAC_NHAN=co xoá khoá và genesis đã sinh (sau đó phải besu-keygen + besu-reset)"

config:
	$(COMPOSE) --profile giam-sat config --quiet && echo "docker-compose.yml hợp lệ"

keygen:
	bash scripts/sinh-khoa.sh

up:
	@test -f generated/config/genesis.json || bash scripts/sinh-khoa.sh
	$(COMPOSE) $(PROFILE) up -d --wait --wait-timeout 300
	bash scripts/cho-khoi.sh

down:
	$(COMPOSE) --profile giam-sat down

reset:
	$(COMPOSE) --profile giam-sat down -v

health:
	bash scripts/kiem-suc-khoe.sh

drill:
	bash scripts/dien-tap-mat-node.sh

backup:
	bash scripts/sao-luu-node.sh $(NODE)

xoa-khoa:
	@test "$(XAC_NHAN)" = "co" || { echo "Thêm XAC_NHAN=co để xoá khoá đã sinh."; exit 1; }
	rm -rf generated
