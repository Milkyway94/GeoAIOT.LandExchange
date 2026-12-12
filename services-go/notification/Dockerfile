# notification-service. Ngữ cảnh build là gốc kho (cần libs/go vì go.mod dùng replace):
#   docker build -f services-go/notification/Dockerfile -t gddd/notification-service .
FROM golang:1.25-alpine AS build
ENV GOTOOLCHAIN=local CGO_ENABLED=0
WORKDIR /src
COPY libs/go/go.mod libs/go/go.sum ./libs/go/
COPY services-go/notification/go.mod services-go/notification/go.sum ./services-go/notification/
WORKDIR /src/services-go/notification
RUN go mod download
WORKDIR /src
COPY libs/go ./libs/go
COPY services-go/notification ./services-go/notification
WORKDIR /src/services-go/notification
ARG VERSION=dev
RUN go build -trimpath -ldflags="-s -w -X main.version=${VERSION}" -o /out/notification-service ./cmd/notification-service

FROM gcr.io/distroless/static-debian12:nonroot
COPY --from=build /out/notification-service /notification-service
EXPOSE 8080
USER nonroot:nonroot
HEALTHCHECK --interval=10s --timeout=3s --retries=5 CMD ["/notification-service", "-healthcheck"]
ENTRYPOINT ["/notification-service"]
