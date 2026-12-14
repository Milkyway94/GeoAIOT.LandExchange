# Giả lập tổ chức chứng thực chữ ký số (CA). Thư viện chuẩn Go cộng golang.org/x/crypto/ocsp.
FROM golang:1.25-alpine AS build
WORKDIR /src
ENV GOTOOLCHAIN=local
COPY go.mod go.sum ./
RUN go mod download
COPY *.go ./
RUN go vet ./... && go test ./... && CGO_ENABLED=0 go build -trimpath -ldflags="-s -w" -o /out/ca-mock . && mkdir -p /out/data

FROM gcr.io/distroless/static-debian12:nonroot
COPY --from=build /out/ca-mock /ca-mock
# Thư mục giữ khoá giả lập qua các lần khởi động (gắn volume ở Compose); thuộc nonroot để volume mới tạo
# nhận đúng chủ sở hữu (task T2.15).
COPY --from=build --chown=65532:65532 /out/data /data
EXPOSE 8080
USER nonroot:nonroot
HEALTHCHECK --interval=10s --timeout=3s --retries=5 CMD ["/ca-mock", "-healthcheck"]
ENTRYPOINT ["/ca-mock"]
