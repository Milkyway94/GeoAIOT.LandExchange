# Giả lập Kho bạc Nhà nước (đầu nối treasury). Chỉ thư viện chuẩn Go, không tải gói ngoài.
FROM golang:1.25-alpine AS build
WORKDIR /src
ENV GOTOOLCHAIN=local
COPY go.mod ./
COPY *.go ./
RUN go vet ./... && go test ./... && CGO_ENABLED=0 go build -trimpath -ldflags="-s -w" -o /out/treasury-mock .

FROM gcr.io/distroless/static-debian12:nonroot
COPY --from=build /out/treasury-mock /treasury-mock
EXPOSE 8080
USER nonroot:nonroot
HEALTHCHECK --interval=10s --timeout=3s --retries=5 CMD ["/treasury-mock", "-healthcheck"]
ENTRYPOINT ["/treasury-mock"]
