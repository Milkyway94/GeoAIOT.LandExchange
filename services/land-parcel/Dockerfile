# land-parcel-service. Ngữ cảnh build là gốc kho (cần libs/dotnet và contracts/proto):
#   docker build -f services/land-parcel/Dockerfile -t gddd/land-parcel-service .
# Publish thường (chưa NativeAOT: EF Core + NetTopologySuite cần mô hình biên dịch sẵn, xem báo cáo T1.6).
# Chạy bằng người dùng không phải root ($APP_UID của ảnh .NET chính thức).

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY libs/dotnet/ libs/dotnet/
COPY contracts/proto/ contracts/proto/
COPY services/land-parcel/ services/land-parcel/
RUN dotnet publish services/land-parcel/src/LandParcel.Api/LandParcel.Api.csproj \
      -c Release -o /app --nologo \
    && cp services/land-parcel/data/admin-units.sample.json /app/admin-units.sample.json

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build --chown=root:root /app ./
ENV ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=1
USER $APP_UID
EXPOSE 8080 8081
ENTRYPOINT ["dotnet", "LandParcel.Api.dll"]
