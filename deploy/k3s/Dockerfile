# ThreeDScan.Api — Linux 容器（k3s）
#
# 建置（在 repo 根目錄）：
#   docker build -f deploy/k3s/Dockerfile -t threedscan-api:linux-1 .
#
# 以 -p:ThreeDScanLinux=true 改目標 net10.0、關 WPF（見各 csproj 的說明）。
# Linux 版沒有 Keyence LJ-S8 SDK：面掃描／孔洞／儀器校正實拍回 SCANNER_SDK_UNAVAILABLE；
# 線掃描（SICK，TCP）、任務查詢、callback、回放（SurfaceScan:UseExistingPly）可用。

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# 先還原（只帶 csproj 與相依 DLL，讓還原層可快取）
COPY NuGet.config ./
COPY ThreeDScan.Domain/ThreeDScan.Domain.csproj ThreeDScan.Domain/
COPY ThreeDScan.Application/ThreeDScan.Application.csproj ThreeDScan.Application/
COPY ThreeDScan.Infrastructure/ThreeDScan.Infrastructure.csproj ThreeDScan.Infrastructure/
COPY PlyProcessor.Core/PlyProcessor.Core.csproj PlyProcessor.Core/
COPY ThreeDScan.Api/ThreeDScan.Api.csproj ThreeDScan.Api/
RUN dotnet restore ThreeDScan.Api/ThreeDScan.Api.csproj -p:ThreeDScanLinux=true

COPY dll/ dll/
COPY libs/ libs/
COPY ThreeDScan.Domain/ ThreeDScan.Domain/
COPY ThreeDScan.Application/ ThreeDScan.Application/
COPY ThreeDScan.Infrastructure/ ThreeDScan.Infrastructure/
COPY PlyProcessor.Core/ PlyProcessor.Core/
COPY ThreeDScan.Api/ ThreeDScan.Api/
RUN dotnet publish ThreeDScan.Api/ThreeDScan.Api.csproj -c Release -p:ThreeDScanLinux=true \
        --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    Storage__ContentsRoot=/data/contents \
    Storage__ExportRoot=/data/export \
    DOTNET_gcServer=0

RUN mkdir -p /data/contents /data/export && chown -R app:app /data
USER app
VOLUME ["/data"]
EXPOSE 8080
ENTRYPOINT ["dotnet", "ThreeDScan.Api.dll"]
