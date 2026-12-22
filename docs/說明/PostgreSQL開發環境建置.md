# PostgreSQL 開發環境建置

給 ThreeDScan 開發人員：在自己的電腦建立資料庫，讓 API、WPF 和測試能執行。

- 資料庫：PostgreSQL 17（與 k3s 正式環境同版）
- 存取方式：Dapper＋Repository，不使用 EF Core，沒有 migration
- 套件：Dapper 2.1.66、Npgsql 9.0.2

## 1. 快速建置

先安裝並開啟 Docker Desktop，然後在專案根目錄執行：

```powershell
.\database\setup-dev-db.bat -SetEnv
```

完成後**重新開啟 Visual Studio 與終端機**，環境變數才會生效。

批次檔會建立容器 `threedscan-pg`、帳號、兩個資料庫、13 張資料表和種子資料。可以重複執行，已有的資料不會被覆寫。

| 參數 | 用途 |
|---|---|
| `-SetEnv` | 把連線字串寫入使用者環境變數 |
| `-Port 5433` | 5432 已被占用時改用其他埠 |
| `-Mode local` | 不用 Docker，改用本機安裝的 PostgreSQL 17（會詢問 `postgres` 密碼） |
| `-Password xxx` | 變更開發密碼，預設 `dev`。要在第一次建立時指定 |
| `-Reset` | **刪除**並重建兩個開發資料庫，執行前會要求確認 |

### 連線資訊（只供本機開發）

| 項目 | 值 |
|---|---|
| 主機／埠 | `localhost`／`5432` |
| 開發資料庫 | `threedscan` |
| 測試資料庫 | `threedscan_test` |
| 帳號／密碼 | `threedscan`／`dev` |
| 管理者（Docker 模式） | `postgres`／`dev` |

可用 DBeaver、pgAdmin 連線，或直接進入 psql：

```powershell
docker exec -it threedscan-pg psql -U threedscan -d threedscan
```

## 2. 連線字串

程式讀環境變數 `ConnectionStrings__ThreeDScan`（兩個底線），優先於 `appsettings.json`。

```powershell
# 只對目前的終端機有效；-SetEnv 則是寫入使用者環境變數
$env:ConnectionStrings__ThreeDScan = 'Host=localhost;Port=5432;Database=threedscan;Username=threedscan;Password=dev'
```

> **注意**
> - `appsettings.json` 預設指向 k3s 共用庫且不含密碼。沒設環境變數時會連線失敗，這是刻意的，避免開發時誤寫正式資料。
> - 開發時**不要連正式庫 `threedscan`**：API 一啟動，就會把庫內所有未完成的任務標成失敗。
> - 密碼不要寫進 `appsettings.json`。

### IdP secret 與掃描資料夾（執行 WPF 必須設定）

Debug 建置的 WPF 啟動時會自動登入 IdP。repo 不存放 secret，第一次執行前先向專案負責人取得；`Storage:ContentsRoot` 預設是另一台電腦的路徑，也要改成自己電腦可寫入的資料夾。在專案根目錄設定一次：

```powershell
dotnet user-secrets set "Authentication:ClientSecret" "<向專案負責人取得>" --project ThreeDScan
dotnet user-secrets set "Storage:ContentsRoot" "D:\ThreeDScan\contents" --project ThreeDScan
```

- 值存在自己的使用者目錄，不會進 git；WPF 與 API 共用同一份，不必設兩次。
- 沒設定時，WPF 會跳出「請設定 Authentication:ClientSecret」並結束。不測登入可把 `ThreeDScan/appsettings.Development.json` 的 `Authentication:Enabled` 改成 `false`（不要 commit）。
- 資料庫連線也可以用同樣方式設定，鍵名是 `ConnectionStrings:ThreeDScan`。環境變數有設定時，以環境變數為準。
- user-secrets 只在開發時有效（WPF 的 Debug 建置、API 的 Development 環境）。正式主機用環境變數 `Authentication__ClientSecret`；API 啟用身分驗證但沒設時，callback 全部失敗並記錄錯誤。

## 3. 確認可以執行

```powershell
# 執行 API（http://localhost:5295）。校正內容資料夾改成自己電腦的路徑
$env:Storage__ContentsRoot = 'D:\3DScan\contents'
dotnet run --project ThreeDScan.Api --launch-profile http

# 另開一個終端機：應回傳兩點校正值
Invoke-RestMethod http://localhost:5295/api/scanners/LINE-LIDAR-01/settings

# Repository 測試：應顯示「全部通過：11 項」
$env:THREEDSCAN_TEST_PG = 'Host=localhost;Port=5432;Database=threedscan_test;Username=threedscan;Password=dev'
dotnet run --project tests/ThreeDScan.Repository.Regression
```

種子資料的兩點校正和掃描器設定都是**佔位值**，不能用於實際量測。

## 4. 手動建立資料庫

批次檔執行的就是下面這些檔案，順序不能調換。以下以本機安裝的 `psql` 為例，在 `database` 資料夾執行：

```powershell
psql -U postgres -d postgres -v ON_ERROR_STOP=1 -v app_password=dev -f create-database.pg.sql
psql -h localhost -U threedscan -d threedscan -v ON_ERROR_STOP=1 -f schema-full-deploy.pg.sql
psql -h localhost -U threedscan -d threedscan -v ON_ERROR_STOP=1 -f seed-test-machine.pg.sql
```

| 檔案 | 執行身分 | 內容 |
|---|---|---|
| `create-database.pg.sql` | `postgres` | 建立帳號與兩個資料庫 |
| `schema-full-deploy.pg.sql` | `threedscan` | 13 張資料表與索引 |
| `seed-test-machine.pg.sql` | `threedscan` | 測試用掃描器設定 |

沒有 psql、想在 DBeaver 或 pgAdmin 手動建庫時，用管理者逐句執行：

```sql
CREATE ROLE threedscan LOGIN PASSWORD 'dev';
CREATE DATABASE threedscan OWNER threedscan ENCODING 'UTF8' TEMPLATE template0;
CREATE DATABASE threedscan_test OWNER threedscan ENCODING 'UTF8' TEMPLATE template0;
```

接著改用 `threedscan` 帳號連到 `threedscan` 資料庫，執行建表檔。種子檔含 psql 專用指令，只能用 `psql` 執行。

正式環境的建置步驟不同，見 [deploy/k3s/README.md](../../deploy/k3s/README.md)。

## 5. 資料表一覽

| 資料表 | 用途 | 主鍵 | 說明 |
|---|---|---|---|
| [`compensationhistory`](#compensationhistory) | 儀器校正補償歷程 | `id` | 每次校正新增一列，最新一列即目前生效的補償 |
| [`scannerconfig`](#scannerconfig) | 面掃描器設定 | `scannerid` | 每台一列：Reference 座標、球徑、基準面 ROI |
| [`scannerprogramsettings`](#scannerprogramsettings) | 目前生效的拍攝參數 | `scannerid, programno` | 每台、每個程式編號一列，參數為二進位 |
| [`scannerprogramsettingshistory`](#scannerprogramsettingshistory) | 拍攝參數歷程 | `id` | 每次儲存新增一列，與上表在同一交易寫入 |
| [`scannerprogramgroupname`](#scannerprogramgroupname) | 拍攝群組顯示名稱 | `scannerid, programno` | 首次讀取時自動補齊 16 組預設名稱 |
| [`instrumentcalibrationtask`](#instrumentcalibrationtask) | 儀器校正任務 | `taskid` | 兩次拍攝的中間狀態 |
| [`linescannersettings`](#linescannersettings) | 線掃描器設定 | `scannerid` | 每台一列：桌面兩點校正與 ROI |
| [`rollercalibration`](#rollercalibration) | 滾輪校正基準 | `scannerid` | 每台一列 |
| [`jobthickness`](#jobthickness) | 工單兩翼厚度 | `jobid` | 每張工單一列 |
| [`scantask`](#scantask) | 掃描任務 | `taskid` | 一列存整份任務 JSON，其餘欄位供查詢 |
| [`systemconfig`](#systemconfig) | 系統設定 | `configkey` | 鍵值；API 啟動時自動補預設值 |
| [`operationlog`](#operationlog) | 操作稽核紀錄 | `id` | 只新增 |
| [`scancalllog`](#scancalllog) | 掃描 API 呼叫紀錄 | `id` | 只新增 |

資料表之間沒有外鍵。`scannerid` 對應 `appsettings.json` 中 `Scanners`／`LineScanners` 的鍵名。

## 6. 資料表語法

以 [`database/schema-full-deploy.pg.sql`](../../database/schema-full-deploy.pg.sql) 為準；修改資料表時，請同步更新本節。

### compensationhistory

儀器校正補償歷程。每次校正新增一列，最新一列即目前生效的補償。

```sql
CREATE TABLE IF NOT EXISTS compensationhistory (
    id                    bigint GENERATED BY DEFAULT AS IDENTITY,       -- 流水號（自動產生）
    scannerid             varchar(50) NOT NULL,                          -- 掃描器編號
    offsetx               double precision NOT NULL,                     -- 補償 X (mm)
    offsety               double precision NOT NULL,                     -- 補償 Y (mm)
    offsetz               double precision NOT NULL,                     -- 補償 Z (mm)
    rmse                  double precision NOT NULL,                     -- 校正 RMSE (mm)
    machinearea           varchar(20) NOT NULL,                          -- 產線區域（printing／cutting）
    calibratedat          timestamptz NOT NULL,                          -- 校正完成時刻
    operator              varchar(100) NULL,                             -- 操作者
    traceid               varchar(64) NOT NULL,                          -- 追溯 ID
    CONSTRAINT pk_compensationhistory PRIMARY KEY (id)
);
CREATE INDEX IF NOT EXISTS ix_compensationhistory_scannerid_calibratedat ON compensationhistory (scannerid, calibratedat);
```

### scannerconfig

面掃描器設定。每台一列：Reference 座標、球徑、基準面 ROI。

```sql
CREATE TABLE IF NOT EXISTS scannerconfig (
    scannerid             varchar(50) NOT NULL,                          -- 掃描器編號
    refpatternx           double precision NOT NULL,                     -- Ref 圖樣 X (mm)
    refpatterny           double precision NOT NULL,                     -- Ref 圖樣 Y (mm)
    refspherex            double precision NOT NULL,                     -- Ref 球心 X (mm)
    refspherey            double precision NOT NULL,                     -- Ref 球心 Y (mm)
    contentsfolder        varchar(500) NOT NULL,                         -- Contents 資料夾路徑
    updatedat             timestamptz NOT NULL,                          -- 最後更新時刻
    updatedby             varchar(100) NULL,                             -- 最後更新者
    traceid               varchar(64) NOT NULL,                          -- 追溯 ID
    expectedballdiameter  double precision NULL,                         -- 預期球直徑 (mm)
    diametertolerance     double precision NULL,                         -- 球徑容差 (mm)
    maxdiametererror      double precision NULL,                         -- 球徑允許最大誤差 (mm)
    ballcount             integer NULL,                                  -- 預期球數
    datumplaneenabled     boolean NULL,                                  -- 是否啟用基準面量測
    datumplanecenterx     double precision NULL,                         -- 基準面 ROI 中心 X (mm)
    datumplanecentery     double precision NULL,                         -- 基準面 ROI 中心 Y (mm)
    datumplanewidth       double precision NULL,                         -- 基準面 ROI 寬度 (mm)
    datumplaneheight      double precision NULL,                         -- 基準面 ROI 高度 (mm)
    datumplaneangle       double precision NULL,                         -- 基準面 ROI 旋轉角（度）
    CONSTRAINT pk_scannerconfig PRIMARY KEY (scannerid)
);
```

### scannerprogramsettings

目前生效的拍攝參數。每台、每個程式編號一列，參數為二進位。

```sql
CREATE TABLE IF NOT EXISTS scannerprogramsettings (
    scannerid             varchar(50) NOT NULL,                          -- 掃描器編號
    programno             smallint NOT NULL,                             -- Navigator 程式編號（0～15）
    settingsblob          bytea NOT NULL,                                -- 設定二進位內容
    settingshash          bytea NOT NULL,                                -- 設定雜湊
    updatedat             timestamptz NOT NULL,                          -- 最後更新時刻
    updatedby             varchar(100) NULL,                             -- 最後更新者
    traceid               varchar(64) NOT NULL,                          -- 追溯 ID
    source                varchar(20) NOT NULL,                          -- 寫入來源
    CONSTRAINT pk_scannerprogramsettings PRIMARY KEY (scannerid, programno)
);
```

### scannerprogramsettingshistory

拍攝參數歷程。每次儲存新增一列，與上表在同一交易寫入。

```sql
CREATE TABLE IF NOT EXISTS scannerprogramsettingshistory (
    id                    bigint GENERATED BY DEFAULT AS IDENTITY,       -- 流水號（自動產生）
    scannerid             varchar(50) NOT NULL,                          -- 掃描器編號
    programno             smallint NOT NULL,                             -- Navigator 程式編號（0～15）
    settingsblob          bytea NOT NULL,                                -- 設定二進位內容
    settingshash          bytea NOT NULL,                                -- 設定雜湊
    savedat               timestamptz NOT NULL,                          -- 存檔時刻
    updatedby             varchar(100) NULL,                             -- 最後更新者
    traceid               varchar(64) NOT NULL,                          -- 追溯 ID
    source                varchar(20) NOT NULL,                          -- 寫入來源
    CONSTRAINT pk_scannerprogramsettingshistory PRIMARY KEY (id)
);
CREATE INDEX IF NOT EXISTS ix_scannerprogramsettingshistory_scannerid_programno_savedat ON scannerprogramsettingshistory (scannerid, programno, savedat);
```

### scannerprogramgroupname

拍攝群組顯示名稱。首次讀取時自動補齊 16 組預設名稱。

```sql
CREATE TABLE IF NOT EXISTS scannerprogramgroupname (
    scannerid             varchar(50) NOT NULL,                          -- 掃描器編號
    programno             smallint NOT NULL,                             -- Navigator 程式編號（0～15）
    displayname           varchar(100) NOT NULL,                         -- 群組顯示名稱
    updatedat             timestamptz NOT NULL,                          -- 最後更新時刻
    updatedby             varchar(100) NULL,                             -- 最後更新者
    CONSTRAINT pk_scannerprogramgroupname PRIMARY KEY (scannerid, programno)
);
```

### instrumentcalibrationtask

儀器校正任務。兩次拍攝的中間狀態。

```sql
CREATE TABLE IF NOT EXISTS instrumentcalibrationtask (
    taskid                varchar(64) NOT NULL,                          -- 任務編號
    scannerid             varchar(50) NOT NULL,                          -- 掃描器編號
    status                varchar(20) NOT NULL,                          -- Pending／Completed／Expired
    createdat             timestamptz NOT NULL,                          -- 建立時刻
    updatedat             timestamptz NOT NULL,                          -- 最後更新時刻
    expiresat             timestamptz NOT NULL,                          -- 逾時時刻
    expectedx             double precision NOT NULL,                     -- 預期掃描器位置 X (mm)
    expectedy             double precision NOT NULL,                     -- 預期掃描器位置 Y (mm)
    expectedz             double precision NOT NULL,                     -- 預期掃描器位置 Z (mm)
    ballcount             integer NOT NULL,                              -- 標準球數量
    scannertofloorz       double precision NOT NULL,                     -- 掃描器至地面 Z (mm)
    actualx               double precision NOT NULL,                     -- 第一次拍攝推得的實際 X (mm)
    actualy               double precision NOT NULL,                     -- 第一次拍攝推得的實際 Y (mm)
    rmse                  double precision NOT NULL,                     -- 第一次拍攝 RMSE (mm)
    framejson             text NULL,                                     -- 第一次拍攝幀資料 JSON
    traceidseq1           varchar(64) NULL,                              -- 第一次拍攝追溯 ID
    CONSTRAINT pk_instrumentcalibrationtask PRIMARY KEY (taskid)
);
CREATE INDEX IF NOT EXISTS ix_instrumentcalibrationtask_scannerid_status ON instrumentcalibrationtask (scannerid, status);
CREATE INDEX IF NOT EXISTS ix_instrumentcalibrationtask_expiresat ON instrumentcalibrationtask (expiresat);
```

### linescannersettings

線掃描器設定。每台一列：桌面兩點校正與 ROI。

```sql
CREATE TABLE IF NOT EXISTS linescannersettings (
    scannerid             varchar(50) NOT NULL,                          -- 掃描器編號
    calibrationfirstx     double precision NULL,                         -- 桌面校正第一點 X
    calibrationfirsty     double precision NULL,                         -- 桌面校正第一點 Y
    calibrationsecondx    double precision NULL,                         -- 桌面校正第二點 X
    calibrationsecondy    double precision NULL,                         -- 桌面校正第二點 Y
    roixmin               double precision NULL,                         -- ROI xmin
    roixmax               double precision NULL,                         -- ROI xmax
    roiymin               double precision NULL,                         -- ROI ymin
    roiymax               double precision NULL,                         -- ROI ymax
    updatedat             timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP, -- 最後更新
    traceid               varchar(64) NOT NULL DEFAULT '',               -- 追溯 ID
    CONSTRAINT pk_linescannersettings PRIMARY KEY (scannerid)
);
```

### rollercalibration

滾輪校正基準。每台一列。

```sql
CREATE TABLE IF NOT EXISTS rollercalibration (
    scannerid             varchar(50) NOT NULL,                          -- 掃描器編號
    zdistance             double precision NOT NULL,                     -- 掃描器到滾輪的距離 (mm)
    calibratedat          timestamptz NOT NULL,                          -- 校正完成時間
    traceid               varchar(64) NOT NULL,                          -- 追溯 ID
    CONSTRAINT pk_rollercalibration PRIMARY KEY (scannerid)
);
```

### jobthickness

工單兩翼厚度。每張工單一列。

```sql
CREATE TABLE IF NOT EXISTS jobthickness (
    jobid                 varchar(64) NOT NULL,                          -- 工單號
    thicknessa            double precision NOT NULL,                     -- 翼 A 厚度（mm）
    thicknessb            double precision NOT NULL,                     -- 翼 B 厚度（mm）
    thicknessaonlowflange boolean NOT NULL,                              -- 夾具 A 是否對到直方圖較低的那翼
    scannerid             varchar(50) NOT NULL,                          -- 寫入時的掃描器編號
    measuredat            timestamptz NOT NULL,                          -- 寫入時間
    traceid               varchar(64) NOT NULL,                          -- 寫入當次追溯 ID
    CONSTRAINT pk_jobthickness PRIMARY KEY (jobid)
);
```

### scantask

掃描任務。一列存整份任務 JSON，其餘欄位供查詢。

```sql
CREATE TABLE IF NOT EXISTS scantask (
    taskid                varchar(100) NOT NULL,                         -- 任務編號
    kind                  varchar(30) NOT NULL,                          -- 種類（Surface／Hole／Line／Calibration）
    status                varchar(20) NOT NULL,                          -- 狀態
    phase                 varchar(40) NOT NULL,                          -- 階段
    scannerid             varchar(50) NOT NULL,                          -- 掃描器編號
    jobid                 varchar(64) NULL,                              -- 工單號
    documentjson          text NOT NULL,                                 -- 整份 TaskDocument JSON
    createdat             timestamptz NOT NULL,                          -- 建立時刻
    updatedat             timestamptz NOT NULL,                          -- 最後更新時刻
    callbackurl           varchar(1000) NULL,                            -- 回呼 URL
    callbackdelivered     boolean NOT NULL DEFAULT false,                -- 回呼是否已送達
    callbackattempts      integer NOT NULL DEFAULT 0,                    -- 已嘗試回呼次數
    callbacklasterror     varchar(500) NULL,                             -- 最後一次回呼錯誤
    callbacknextattemptat timestamptz NULL,                              -- 下次回呼時刻
    CONSTRAINT pk_scantask PRIMARY KEY (taskid)
);
CREATE INDEX IF NOT EXISTS ix_scantask_status_updatedat ON scantask (status, updatedat);
CREATE INDEX IF NOT EXISTS ix_scantask_kind_status ON scantask (kind, status);
CREATE INDEX IF NOT EXISTS ix_scantask_callbacknextattemptat ON scantask (callbacknextattemptat);
```

### systemconfig

系統設定。鍵值；API 啟動時自動補預設值。

```sql
CREATE TABLE IF NOT EXISTS systemconfig (
    configkey             varchar(100) NOT NULL,                         -- 設定鍵
    configvalue           text NOT NULL,                                 -- 設定值
    updatedat             timestamptz NOT NULL,                          -- 最後更新時刻
    CONSTRAINT pk_systemconfig PRIMARY KEY (configkey)
);
```

### operationlog

操作稽核紀錄。只新增。

```sql
CREATE TABLE IF NOT EXISTS operationlog (
    id                    bigint GENERATED BY DEFAULT AS IDENTITY,       -- 流水號（自動產生）
    timestamp             timestamptz NOT NULL,                          -- 紀錄時刻
    traceid               varchar(64) NOT NULL,                          -- 追溯 ID
    clientid              varchar(100) NOT NULL,                         -- 呼叫端識別
    operator              varchar(100) NULL,                             -- 操作者
    action                varchar(50) NOT NULL,                          -- 動作名稱
    target                varchar(100) NULL,                             -- 操作對象
    result                varchar(10) NOT NULL,                          -- Success 或 Fail
    errorcode             varchar(30) NULL,                              -- 失敗時的錯誤碼
    detail                text NULL,                                     -- 補充說明
    CONSTRAINT pk_operationlog PRIMARY KEY (id)
);
CREATE INDEX IF NOT EXISTS ix_operationlog_timestamp ON operationlog (timestamp);
CREATE INDEX IF NOT EXISTS ix_operationlog_traceid ON operationlog (traceid);
CREATE INDEX IF NOT EXISTS ix_operationlog_action_timestamp ON operationlog (action, timestamp);
```

### scancalllog

掃描 API 呼叫紀錄。只新增。

```sql
CREATE TABLE IF NOT EXISTS scancalllog (
    id                    bigint GENERATED BY DEFAULT AS IDENTITY,       -- 流水號（自動產生）
    timestamp             timestamptz NOT NULL,                          -- 呼叫時刻
    traceid               varchar(64) NOT NULL,                          -- 追溯 ID
    action                varchar(50) NOT NULL,                          -- 動作名稱
    scannerid             varchar(50) NULL,                              -- 掃描器編號
    jobid                 varchar(64) NULL,                              -- 工單號
    taskid                varchar(64) NULL,                              -- 任務識別碼
    seq                   integer NULL,                                  -- 段落序號
    success               boolean NOT NULL,                              -- 是否成功
    errorcode             varchar(30) NULL,                              -- 失敗時的錯誤碼
    errormessage          varchar(500) NULL,                             -- 失敗時的說明
    requestjson           text NULL,                                     -- 請求 JSON
    responsejson          text NULL,                                     -- 回應 JSON
    pointcloudpath        varchar(1000) NULL,                            -- 點雲檔路徑
    pointcloudsha256      varchar(64) NULL,                              -- 點雲 SHA-256
    zippath               varchar(1000) NULL,                            -- ZIP 路徑
    zipsha256             varchar(64) NULL,                              -- ZIP SHA-256
    CONSTRAINT pk_scancalllog PRIMARY KEY (id)
);
CREATE INDEX IF NOT EXISTS ix_scancalllog_timestamp ON scancalllog (timestamp);
CREATE INDEX IF NOT EXISTS ix_scancalllog_traceid ON scancalllog (traceid);
CREATE INDEX IF NOT EXISTS ix_scancalllog_jobid_timestamp ON scancalllog (jobid, timestamp);
CREATE INDEX IF NOT EXISTS ix_scancalllog_action_timestamp ON scancalllog (action, timestamp);
CREATE INDEX IF NOT EXISTS ix_scancalllog_taskid ON scancalllog (taskid);
```

## 7. 常用 SQL

### 查詢

```sql
-- 目前生效的補償值
SELECT DISTINCT ON (scannerid) scannerid, offsetx, offsety, offsetz, rmse, calibratedat
FROM compensationhistory
ORDER BY scannerid, calibratedat DESC, id DESC;

-- 未完成的任務
SELECT taskid, kind, status, phase, updatedat
FROM scantask
WHERE status NOT IN ('Completed', 'Failed', 'Aborted')
ORDER BY updatedat DESC;

-- 讀取任務 JSON 內的欄位（documentjson 是 text，要先轉型）
SELECT taskid, documentjson::jsonb ->> 'traceId' AS traceid
FROM scantask
LIMIT 20;

-- 最近一天失敗的 API 呼叫，以台灣時間顯示
SELECT timestamp AT TIME ZONE 'Asia/Taipei' AS 時間, action, scannerid, errorcode, errormessage
FROM scancalllog
WHERE NOT success AND timestamp > now() - interval '1 day'
ORDER BY timestamp DESC
LIMIT 50;

-- 各表大小與概估筆數
SELECT relname, n_live_tup, pg_size_pretty(pg_total_relation_size(relid))
FROM pg_stat_user_tables
ORDER BY pg_total_relation_size(relid) DESC;
```

### 新增或更新

```sql
INSERT INTO systemconfig (configkey, configvalue, updatedat)
VALUES ('WatchdogMinutes', '30', now())
ON CONFLICT (configkey) DO UPDATE SET
    configvalue = EXCLUDED.configvalue,
    updatedat = EXCLUDED.updatedat;
```

### 修改資料表

```sql
ALTER TABLE jobthickness ADD COLUMN IF NOT EXISTS remark varchar(200) NULL;
CREATE INDEX IF NOT EXISTS ix_jobthickness_measuredat ON jobthickness (measuredat);
```

### psql 指令

| 指令 | 用途 |
|---|---|
| `\l` | 列出資料庫 |
| `\dt` | 列出資料表 |
| `\d scantask` | 查看欄位與索引 |
| `\x` | 切換直式顯示 |
| `\q` | 離開 |

### 備份與還原

```powershell
docker exec threedscan-pg pg_dump -U threedscan -d threedscan -Fc -f /tmp/threedscan.dump
docker cp threedscan-pg:/tmp/threedscan.dump .

docker cp .\threedscan.dump threedscan-pg:/tmp/threedscan.dump
docker exec threedscan-pg pg_restore -U threedscan -d threedscan --clean --if-exists /tmp/threedscan.dump
```

## 8. 與 SQL Server 的差異

| SQL Server | PostgreSQL |
|---|---|
| `NVARCHAR(50)`、`NVARCHAR(MAX)` | `varchar(50)`、`text` |
| `FLOAT` | `double precision` |
| `BIT`（`0`／`1`） | `boolean`（`false`／`true`） |
| `TINYINT` | `smallint` |
| `VARBINARY(MAX)` | `bytea` |
| `DATETIMEOFFSET` | `timestamptz` |
| `BIGINT IDENTITY(1,1)` | `bigint GENERATED BY DEFAULT AS IDENTITY` |
| `SYSDATETIMEOFFSET()` | `now()` |
| `SELECT TOP 10 …` | `SELECT … LIMIT 10` |
| `MERGE` | `INSERT … ON CONFLICT` |
| `ISNULL(a, b)` | `COALESCE(a, b)` |
| `[Name]`、`dbo.` | 不使用；一律小寫、不加引號 |

- **大小寫**：表名、欄名不加引號時不分大小寫；**字串內容會分大小寫**，`'J1'` 和 `'j1'` 是不同工單。
- **時間**：`timestamptz` 只存時刻，不保留原本的時差，精度為微秒。

## 9. 開發規範

- SQL 只寫在 `ThreeDScan.Infrastructure/Repositories/`，透過 `IDbConnectionFactory` 取得連線。
- 值一律用參數（`@name`）傳入，不可串接字串。
- 表名與欄名用小寫、不加引號、不加底線。Dapper 對應屬性時不分大小寫，不需另外設定。
- 時間用 `DateTimeOffset`。寫入轉 UTC、讀出轉本地時區由 `DateTimeOffsetTypeHandler` 處理。
- 多個寫入必須一起成功時，使用交易，範例見 `ScannerProgramSettingsRepository`。

```csharp
await using var conn = _connectionFactory.CreateConnection();
return await conn.QueryFirstOrDefaultAsync<JobThicknessRecord>(new CommandDefinition(
    "SELECT jobid, thicknessa, thicknessb FROM jobthickness WHERE jobid = @jobId",
    new { jobId },
    cancellationToken: ct)).ConfigureAwait(false);
```

### 變更資料表時要做的事

1. 修改 `schema-full-deploy.pg.sql` 的 `CREATE TABLE`，供新環境使用。
2. 在同檔加上 `ALTER TABLE … ADD COLUMN IF NOT EXISTS`，供既有資料庫升級；`CREATE TABLE IF NOT EXISTS` **不會**替既有資料表補欄位。
3. 修改對應的 Repository 和本文件第 6 節。
4. 補測試，並執行 Repository 測試。

## 10. 常見問題

| 現象 | 處理 |
|---|---|
| `port is already allocated` | 加 `-Port 5433` |
| `password authentication failed` 或 `No password has been provided` | 環境變數沒設或沒生效，重新開啟 Visual Studio 與終端機 |
| `relation "…" does not exist` | 連錯資料庫，或還沒建表；重新執行批次檔 |
| `Couldn't set integrated security` | 仍在用 SQL Server 的連線字串 |
| 啟動時無法建立校正內容資料夾 | 設定 `Storage__ContentsRoot` 為自己電腦的路徑 |
| 忘記密碼、資料弄亂 | `docker rm -f threedscan-pg` 後 `docker volume rm threedscan-pg-data`，再執行批次檔（**資料會全部刪除**） |

舊 SQL Server 的資料要搬過來時，見 [tools/ThreeDScan.DbMigrate](../../tools/ThreeDScan.DbMigrate/README.md)。
