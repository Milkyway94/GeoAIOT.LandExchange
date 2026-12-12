# blockchain-service. Ngữ cảnh build là gốc kho (cần libs/go vì go.mod dùng replace):
#   docker build -f services-go/blockchain/Dockerfile -t gddd/blockchain-service .
FROM golang:1.25-alpine AS build
ENV GOTOOLCHAIN=local CGO_ENABLED=0
WORKDIR /src
COPY libs/go/go.mod libs/go/go.sum ./libs/go/
COPY services-go/blockchain/go.mod services-go/blockchain/go.sum ./services-go/blockchain/
WORKDIR /src/services-go/blockchain
RUN go mod download
WORKDIR /src
COPY libs/go ./libs/go
COPY services-go/blockchain ./services-go/blockchain
WORKDIR /src/services-go/blockchain
ARG VERSION=dev
RUN go build -trimpath -ldflags="-s -w -X main.version=${VERSION}" -o /out/blockchain-service ./cmd/blockchain-service

FROM gcr.io/distroless/static-debian12:nonroot
COPY --from=build /out/blockchain-service /blockchain-service
EXPOSE 9090 8080
USER nonroot:nonroot
HEALTHCHECK --interval=10s --timeout=3s --retries=5 CMD ["/blockchain-service", "-healthcheck"]
ENTRYPOINT ["/blockchain-service"]
