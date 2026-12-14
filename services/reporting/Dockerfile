# reporting-service. Ngữ cảnh build là gốc kho (cần libs/dotnet và contracts/proto):
#   docker build -f services/reporting/Dockerfile -t gddd/reporting-service .
# Chỉ chép những thư mục cần (xem Dockerfile.dockerignore cạnh tệp này, BuildKit đọc tự động).
#
# Publish phụ thuộc runtime, không NativeAOT (QD-AOT-01, docs/13 mục 13.2; chờ CC-126): EF Core 10, Npgsql EF
# và Confluent.Kafka còn cảnh báo trimming/AOT và kho bật TreatWarningsAsErrors.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY libs/dotnet/ libs/dotnet/
COPY contracts/proto/ contracts/proto/
COPY services/reporting/ services/reporting/
RUN dotnet publish services/reporting/src/Reporting.Api/Reporting.Api.csproj -c Release -o /out --nologo

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /out/ ./
ENV ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=0
# REST (HTTP/1.1), xem Gddd:Http trong appsettings.json. Không có server gRPC.
EXPOSE 8080
# Người dùng không đặc quyền có sẵn trong ảnh aspnet (UID 1654).
USER $APP_UID
ENTRYPOINT ["dotnet", "Gddd.Reporting.Api.dll"]
