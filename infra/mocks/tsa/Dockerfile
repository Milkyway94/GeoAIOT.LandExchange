# Giả lập TSA RFC 3161. Ngữ cảnh build là thư mục này.
FROM golang:1.25-alpine AS build
ENV GOTOOLCHAIN=local CGO_ENABLED=0
WORKDIR /src
COPY go.mod go.sum ./
RUN go mod download
COPY *.go ./
RUN go test ./... && go build -trimpath -ldflags="-s -w" -o /out/tsa-mock . && mkdir -p /out/data

FROM gcr.io/distroless/static-debian12:nonroot
COPY --from=build /out/tsa-mock /tsa-mock
# Thư mục giữ khoá giả lập qua các lần khởi động (gắn volume ở Compose); thuộc nonroot để volume mới tạo
# nhận đúng chủ sở hữu (task T2.15).
COPY --from=build --chown=65532:65532 /out/data /data
EXPOSE 8080
USER nonroot:nonroot
HEALTHCHECK --interval=10s --timeout=3s --retries=5 CMD ["/tsa-mock", "-healthcheck"]
ENTRYPOINT ["/tsa-mock"]
