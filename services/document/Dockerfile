# document-service. Ngữ cảnh build là gốc kho (cần libs/dotnet và contracts/proto):
#   docker build -f services/document/Dockerfile -t gddd/document-service .
# Chỉ chép những thư mục cần (Dockerfile.dockerignore cạnh tệp này, BuildKit đọc tự động).
#
# Publish phụ thuộc runtime, không NativeAOT, theo QD-AOT-01 (docs/13 mục 13.2, CC-126): EF Core 10,
# Npgsql EF và Confluent.Kafka còn cảnh báo trimming/AOT. Chạy bằng người dùng không phải root.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY libs/dotnet/ libs/dotnet/
COPY contracts/proto/ contracts/proto/
COPY services/document/ services/document/
RUN dotnet publish services/document/src/Document.Api/Document.Api.csproj -c Release -o /out --nologo

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build --chown=root:root /out/ ./
ENV ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=0
# REST (HTTP/1.1) và gRPC nội bộ (HTTP/2), xem Gddd:Http trong appsettings.json.
EXPOSE 8080 8081
# Người dùng không đặc quyền có sẵn trong ảnh aspnet (UID 1654).
USER $APP_UID
ENTRYPOINT ["dotnet", "Gddd.Document.Api.dll"]
