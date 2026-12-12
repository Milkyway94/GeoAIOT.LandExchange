# Giả lập VNeID. Chỉ thư viện chuẩn Go, không tải gói ngoài.
FROM golang:1.25-alpine AS build
WORKDIR /src
COPY go.mod ./
COPY *.go ./
COPY data/*.json ./data/
RUN go test ./... && CGO_ENABLED=0 go build -trimpath -ldflags="-s -w" -o /out/vneid-mock .

FROM gcr.io/distroless/static-debian12:nonroot
COPY --from=build /out/vneid-mock /vneid-mock
EXPOSE 8080
USER nonroot:nonroot
HEALTHCHECK --interval=10s --timeout=3s --retries=5 CMD ["/vneid-mock", "-healthcheck"]
ENTRYPOINT ["/vneid-mock"]
