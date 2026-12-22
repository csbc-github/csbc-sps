# ThreeDScan.Api 部署到 k3s（Linux 容器版）

ThreeDScan.Api 原本只能在 Windows 執行（`net10.0-windows`＋WPF＋Keyence SDK）。加上建置開關 `-p:ThreeDScanLinux=true` 後，可以改成 `net10.0` 的 Linux 版。Windows 建置不受影響。

## Linux 版能做什麼

| 功能 | Linux 版 | 說明 |
|---|---|---|
| 任務查詢 `GET /api/tasks/{id}/result`、callback、Watchdog、任務復原 | ✅ | |
| 線掃描（SICK 光達，TCP＋Encoder）與光達設定 API | ✅ | Pod 要能連到 `LineScanners` 設定的光達 IP |
| 面掃描／孔洞的回放（`SurfaceScan:UseExistingPly=true`） | ✅ | 拼接、STEP／GLB、預覽 PNG（改用 `PortablePng`）都可用 |
| 面掃描／孔洞**實拍**、儀器校正、reference-setup | ❌ | Keyence LJ-S8 SDK 只有 Windows 版。這些請求回 `SCANNER_SDK_UNAVAILABLE`（校正端點包成 `CAL_SYS_001`） |

要控制真的 Keyence 面掃描器，API 仍要裝在能連到掃描器的 Windows 主機上。

## 程式改動（Windows 行為不變）

- `ThreeDScan.Api`、`ThreeDScan.Infrastructure`、`PlyProcessor.Core` 的 csproj 加入 `ThreeDScanLinux` 條件：目標改成 `net10.0`、關閉 WPF，並定義 `THREEDSCAN_LINUX`。
- `PlyProcessor.Core/PortablePng.cs`：不依賴其他套件的 PNG 畫布（含 5×7 點陣字）。非 Windows 時，`OrthoViewRenderer` 與 `StitchPlyPreviewRenderer` 改用它產生預覽圖，因為 System.Drawing 從 .NET 7 起只支援 Windows。
- `ScanOrchestrator.CaptureRawPlyAsync`：把實拍部分拆成 `CaptureFromScannerAsync`，並在呼叫前檢查作業系統。原方法的區域變數含 Keyence 型別，一進方法就會載入 Keyence 組件；在 Linux 上這會讓模組初始化失敗，連回放模式都不能用。
- `ScannerCaptureFactory.GetCapture`：非 Windows 時回 `SCANNER_SDK_UNAVAILABLE`，校正流程也受這個防護。

## 部署元件（namespace `threedscan`）

| 元件 | 種類 | 說明 |
|---|---|---|
| 資料庫 | 共用 `das` 命名空間的 `das-postgres` | PostgreSQL 17，帳號 `threedscan`，資料庫 `threedscan_k3s`，連線 `das-postgres.das.svc.cluster.local:5432` |
| `threedscan-db-init` | Job | 執行 `database/schema-full-deploy.pg.sql` 與 `seed-test-machine.pg.sql`，校正內容根目錄設為 `/data/contents/`。腳本可以重複執行 |
| `threedscan-api` | Deployment（1 副本、Recreate）＋NodePort **30341** | 資料放在 `/data`（PVC 50Gi），其中 `contents/` 放校正預覽，`export/` 放 PLY、ZIP、GLB |
| `threedscan-secrets` | Secret（手動建立，不放進 yaml） | `db-password`、`connection-string`、`idp-client-secret`（IdP 的 ClientSecret） |
| `threedscan-db-scripts` | ConfigMap（手動建立） | 兩支 SQL 腳本 |

## 部署步驟

```bash
# 1. 建置映像（在 repo 根目錄）
docker build -f deploy/k3s/Dockerfile -t threedscan-api:linux-2 .
docker save threedscan-api:linux-2 | gzip > tds-api.tar.gz

# 2. 傳到 k3s 主機並匯入（ctr 不能讀 sudo 管線，要先解壓成檔案）
scp tds-api.tar.gz database/schema-full-deploy.pg.sql database/seed-test-machine.pg.sql deploy/k3s/threedscan.yaml <user>@<k3s>:/tmp/
gunzip /tmp/tds-api.tar.gz && sudo k3s ctr -n k8s.io images import /tmp/tds-api.tar

# 3. 第一次部署：建立資料庫帳號、Secret（密碼在主機上產生）與 ConfigMap
sudo k3s kubectl create namespace threedscan
PW="$(openssl rand -hex 24)"
read -rsp "IdP ClientSecret: " IDP_SECRET; echo   # 向 IdP 管理者取得
sudo k3s kubectl -n das exec -i das-postgres-0 -- psql -U das -d postgres -v ON_ERROR_STOP=1 <<SQL
CREATE ROLE threedscan LOGIN PASSWORD '$PW';
CREATE DATABASE threedscan OWNER threedscan;
CREATE DATABASE threedscan_k3s OWNER threedscan;
REVOKE CONNECT ON DATABASE threedscan, threedscan_k3s FROM PUBLIC;
SQL
sudo k3s kubectl -n threedscan create secret generic threedscan-secrets \
  --from-literal=db-password="$PW" \
  --from-literal=connection-string="Host=das-postgres.das.svc.cluster.local;Port=5432;Database=threedscan_k3s;Username=threedscan;Password=$PW" \
  --from-literal=idp-client-secret="$IDP_SECRET"
unset PW IDP_SECRET
cd /tmp && sudo k3s kubectl -n threedscan create configmap threedscan-db-scripts \
  --from-file=schema-full-deploy.pg.sql --from-file=seed-test-machine.pg.sql

# 現場主機用的 threedscan 庫：這裡只建表，資料用 tools/ThreeDScan.DbMigrate 搬入（或執行種子腳本）
sudo k3s kubectl -n das exec -i das-postgres-0 -- psql -U das -d threedscan -v ON_ERROR_STOP=1 \
  -c 'SET ROLE threedscan' -f - < /tmp/schema-full-deploy.pg.sql

# 4. 套用
sudo k3s kubectl apply -f /tmp/threedscan.yaml
```

**更新版本**：映像拉取政策是 `IfNotPresent`。用原標籤重新匯入後，要執行 `kubectl -n threedscan rollout restart deploy/threedscan-api`；也可以改用新標籤並同步修改 yaml。

**首次啟動**：API 可能比初始化 Job 先就緒，連線失敗會重啟，屬正常現象。

**從 SQL Server 版升級**：
- 舊的 `threedscan-secrets`、`threedscan-db-scripts` 和 `threedscan-db-init` Job 內容不同，要先刪除，再照步驟 3、4 重建。
- `kubectl apply` 不會刪除舊的 `threedscan-mssql`（StatefulSet、Service、PVC）。確認資料已搬移、不需要退回後，再手動刪除。
- 資料不會自動搬移，請用 [`tools/ThreeDScan.DbMigrate`](../../tools/ThreeDScan.DbMigrate/README.md)，並在新版 API 第一次啟動前執行。

**一個資料庫只能給一套 API 使用**：API 啟動時會把庫內所有未完成任務標為 `SERVICE_RESTARTED`，callback 也會重複發送。因此現場主機用 `threedscan`，k3s 上的 API 用 `threedscan_k3s`。WPF 不受此限，連現場的 `threedscan`。

**Windows 主機連線**：透過 NodePort `192.168.14.120:30432`（`appsettings.json` 的預設主機），以環境變數 `ConnectionStrings__ThreeDScan` 提供完整連線字串（含密碼），不要把密碼寫進 `appsettings.json`。API 與 WPF 都會讀這個變數。IdP 的 ClientSecret 同樣以環境變數 `Authentication__ClientSecret` 提供；身分驗證啟用時若沒設，API 啟動會記錄錯誤，callback 全部失敗。

## 設定

設定沿用映像內的 `appsettings.json`，再以環境變數覆寫（`區段__鍵`），例如：

| 用途 | 環境變數 |
|---|---|
| 關閉身分驗證（僅限測試） | `Authentication__Enabled=false` |
| 面掃描回放 | `SurfaceScan__UseExistingPly=true`、`SurfaceScan__ExistingPlyPath=/data/replay/xxx.ply` |
| 光達位址 | `LineScanners__LINE-LIDAR-01__Ip=…` |

callback 主機白名單存在資料庫的 SystemConfig `CallbackAllowedHosts`，預設是 `127.0.0.1;localhost`。

## 已知事項

- **查詢區分大小寫**：PostgreSQL 比對字串會分大小寫，`jobId`、`scannerId` 要與寫入時一致。
- **IdP 連線**：身分驗證預設開啟，`Authority` 是 `https://idpapi.csbcnet.com.tw`。2026-12-11 實測時，k3s 主機（192.168.14.120）把 IdP 解析成 192.168.12.120，但 HTTPS 連線逾時，所以真正的 JWT 驗不過。要請網管開通 192.168.14.120 到 IdP 443 埠的連線，或者在測試期暫時關閉驗證。
- **線掃描前置設定**：種子只寫入兩點桌面校正的佔位值，ROI 是空的，所以 `line/start` 會回 `CAL_CFG_001`（請先設定 ROI）。請用 `POST /api/scanners/{id}/roi` 設定。
- `appsettings.json` 會打包進映像，不要在裡面填 IdP 的 ClientSecret 或資料庫密碼。
