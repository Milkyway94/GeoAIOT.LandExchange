# Giả lập Cổng thanh toán Dịch vụ công quốc gia (đầu nối payment_gateway). Chỉ thư viện chuẩn Go, không tải gói ngoài.
FROM golang:1.25-alpine AS build
WORKDIR /src
ENV GOTOOLCHAIN=local
COPY go.mod ./
COPY *.go ./
RUN go vet ./... && go test ./... && CGO_ENABLED=0 go build -trimpath -ldflags="-s -w" -o /out/payment-gateway-mock .

FROM gcr.io/distroless/static-debian12:nonroot
COPY --from=build /out/payment-gateway-mock /payment-gateway-mock
EXPOSE 8080
USER nonroot:nonroot
HEALTHCHECK --interval=10s --timeout=3s --retries=5 CMD ["/payment-gateway-mock", "-healthcheck"]
ENTRYPOINT ["/payment-gateway-mock"]
