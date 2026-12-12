# pricing-service. Ngữ cảnh build là gốc kho (cần libs/dotnet và contracts/proto):
#   docker build -f services/pricing/Dockerfile -t gddd/pricing-service .
# Chỉ chép những thư mục cần (xem Dockerfile.dockerignore cạnh tệp này, BuildKit đọc tự động).
#
# Publish phụ thuộc runtime, không NativeAOT: EF Core 10, Npgsql EF và Confluent.Kafka còn cảnh báo
# trimming/AOT (IL2104, IL3053) và kho bật TreatWarningsAsErrors; kết quả thử ở báo cáo T1.8.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY libs/dotnet/ libs/dotnet/
COPY contracts/proto/ contracts/proto/
COPY services/pricing/ services/pricing/
RUN dotnet publish services/pricing/src/Pricing.Api/Pricing.Api.csproj -c Release -o /out --nologo

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /out/ ./
ENV ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=0
# REST (HTTP/1.1) và gRPC nội bộ (HTTP/2), xem Gddd:Http trong appsettings.json.
EXPOSE 8080 8081
# Người dùng không đặc quyền có sẵn trong ảnh aspnet (UID 1654).
USER $APP_UID
ENTRYPOINT ["dotnet", "Gddd.Pricing.Api.dll"]
