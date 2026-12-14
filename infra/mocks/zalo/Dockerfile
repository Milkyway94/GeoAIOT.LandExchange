# Giả lập Zalo ZNS. Chỉ thư viện chuẩn Go, không tải gói ngoài.
FROM golang:1.25-alpine AS build
ENV GOTOOLCHAIN=local
WORKDIR /src
COPY go.mod ./
COPY *.go ./
RUN go test ./... && CGO_ENABLED=0 go build -trimpath -ldflags="-s -w" -o /out/zalo-mock .

FROM gcr.io/distroless/static-debian12:nonroot
COPY --from=build /out/zalo-mock /zalo-mock
EXPOSE 8080
USER nonroot:nonroot
HEALTHCHECK --interval=10s --timeout=3s --retries=5 CMD ["/zalo-mock", "-healthcheck"]
ENTRYPOINT ["/zalo-mock"]
