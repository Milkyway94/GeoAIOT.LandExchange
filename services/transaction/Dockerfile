# transaction-service. Ngữ cảnh build là gốc kho (cần libs/dotnet và contracts/proto):
#   docker build -f services/transaction/Dockerfile -t gddd/transaction-service .
# Chỉ chép những thư mục cần (Dockerfile.dockerignore cạnh tệp này, BuildKit đọc tự động).
#
# Theo QD-AOT-01 (docs/13 mục 13.2): publish phụ thuộc runtime, không NativeAOT, chạy non-root.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY libs/dotnet/ libs/dotnet/
COPY contracts/proto/ contracts/proto/
COPY services/transaction/ services/transaction/
RUN dotnet publish services/transaction/src/Transaction.Api/Transaction.Api.csproj -c Release -o /out --nologo

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build --chown=root:root /out/ ./
ENV ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=0
# REST (HTTP/1.1) cổng 8080 và gRPC nội bộ (HTTP/2) cổng 8081, xem Kestrel trong appsettings.json.
EXPOSE 8080 8081
# Người dùng không đặc quyền có sẵn trong ảnh aspnet.
USER $APP_UID
ENTRYPOINT ["dotnet", "Transaction.Api.dll"]
