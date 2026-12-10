# integration-gateway. Ngữ cảnh build là gốc kho (cần libs/go vì go.mod dùng replace):
#   docker build -f services-go/integration-gateway/Dockerfile -t gddd/integration-gateway .
FROM golang:1.25-alpine AS build
ENV GOTOOLCHAIN=local CGO_ENABLED=0
WORKDIR /src
COPY libs/go/go.mod libs/go/go.sum ./libs/go/
COPY services-go/integration-gateway/go.mod services-go/integration-gateway/go.sum ./services-go/integration-gateway/
WORKDIR /src/services-go/integration-gateway
RUN go mod download
WORKDIR /src
COPY libs/go ./libs/go
COPY services-go/integration-gateway ./services-go/integration-gateway
WORKDIR /src/services-go/integration-gateway
ARG VERSION=dev
RUN go build -trimpath -ldflags="-s -w -X main.version=${VERSION}" -o /out/integration-gateway ./cmd/integration-gateway

FROM gcr.io/distroless/static-debian12:nonroot
COPY --from=build /out/integration-gateway /integration-gateway
EXPOSE 9090 8080
USER nonroot:nonroot
HEALTHCHECK --interval=10s --timeout=3s --retries=5 CMD ["/integration-gateway", "-healthcheck"]
ENTRYPOINT ["/integration-gateway"]
