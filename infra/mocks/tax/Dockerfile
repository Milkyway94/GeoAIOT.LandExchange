# Giả lập Chi cục Thuế (đầu nối tax). Chỉ thư viện chuẩn Go, không tải gói ngoài.
FROM golang:1.25-alpine AS build
WORKDIR /src
ENV GOTOOLCHAIN=local
COPY go.mod ./
COPY *.go ./
RUN go vet ./... && go test ./... && CGO_ENABLED=0 go build -trimpath -ldflags="-s -w" -o /out/tax-mock .

FROM gcr.io/distroless/static-debian12:nonroot
COPY --from=build /out/tax-mock /tax-mock
EXPOSE 8080
USER nonroot:nonroot
HEALTHCHECK --interval=10s --timeout=3s --retries=5 CMD ["/tax-mock", "-healthcheck"]
ENTRYPOINT ["/tax-mock"]
