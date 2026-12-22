# 舊資料搬移（SQL Server → PostgreSQL）

搬移校正、掃描器參數、工單厚度與系統設定。來源只讀取，不會修改。

不搬：`OperationLog`、`ScanCallLog`、`ScanTask`、`InstrumentCalibrationTask`、`ScannerProgramSettingsHistory`（留在舊庫備查）。

## 步驟

1. 目標先執行 `database/schema-full-deploy.pg.sql`（種子有沒有執行都可以）。
2. 在**新版 API 第一次啟動之前**搬移。API 啟動時會寫入系統設定預設值，之後要加 `--overwrite` 才能蓋過。
3. 先試跑，看過數字再寫入：

```powershell
$env:SOURCE_MSSQL = 'Server=localhost\SQLEXPRESS;Database=ThreeDScan;Integrated Security=True;TrustServerCertificate=True'
$env:TARGET_PG = 'Host=192.168.14.120;Port=30432;Database=threedscan;Username=threedscan;Password=…'
dotnet run --project tools/ThreeDScan.DbMigrate               # 試跑，不寫入
dotnet run --project tools/ThreeDScan.DbMigrate -- --apply    # 寫入
```

## 規則

- 全部在同一個交易，任何一列失敗就整批復原。可以重複執行。
- 目標已有的列預設保留；只有種子佔位值（`traceid = test-machine-seed`）會被取代。
- `--overwrite`：以舊庫覆寫目標既有的設定。上線後不要使用，會蓋掉新的校正。
- `ScannerId` 大小寫不一致時會警告。
