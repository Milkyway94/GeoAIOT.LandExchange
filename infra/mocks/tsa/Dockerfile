# Giả lập TSA RFC 3161. Ngữ cảnh build là thư mục này.
FROM golang:1.25-alpine AS build
ENV GOTOOLCHAIN=local CGO_ENABLED=0
WORKDIR /src
COPY go.mod go.sum ./
RUN go mod download
COPY *.go ./
RUN go test ./... && go build -trimpath -ldflags="-s -w" -o /out/tsa-mock .

FROM gcr.io/distroless/static-debian12:nonroot
COPY --from=build /out/tsa-mock /tsa-mock
EXPOSE 8080
USER nonroot:nonroot
HEALTHCHECK --interval=10s --timeout=3s --retries=5 CMD ["/tsa-mock", "-healthcheck"]
ENTRYPOINT ["/tsa-mock"]
