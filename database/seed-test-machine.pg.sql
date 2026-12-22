-- =============================================================================
-- ThreeDScan 測試機種子資料（PostgreSQL；在 schema-full-deploy.pg.sql 之後執行）
-- 可重複執行：已存在的列不會被覆寫。
--   psql -U threedscan -d threedscan -v ON_ERROR_STOP=1 -f seed-test-machine.pg.sql
-- 校正內容根目錄預設 D:\3DScan\contents\；Linux 請加 -v contents_root=/data/contents/（結尾要有分隔符號）
--
-- 掃描器 IP 不在資料庫，在 appsettings.json 的 Scanners／LineScanners。
-- =============================================================================
\if :{?contents_root}
\else
  \set contents_root 'D:\\3DScan\\contents\\'
\endif

BEGIN;

-- 面掃描 LJ：沒有列會回 CAL_CFG_001。Ref* 全為 0 時，要先連上 LJ 呼叫 reference-setup，或從舊庫匯入。
INSERT INTO scannerconfig (
    scannerid, refpatternx, refpatterny, refspherex, refspherey, contentsfolder,
    updatedat, updatedby, traceid,
    expectedballdiameter, diametertolerance, maxdiametererror, ballcount, datumplaneenabled)
SELECT id, 0, 0, 0, 0, :'contents_root' || id,
       CURRENT_TIMESTAMP, 'seed', 'test-machine-seed',
       25.4, 0.5, 0.5, 3, false
FROM (VALUES ('SURF-CAM-01'), ('SURF-CAM-02')) AS s (id)
ON CONFLICT (scannerid) DO NOTHING;

-- 線掃描：兩點為佔位值，請改成現場 profile 點選結果，或從舊庫匯入。
INSERT INTO linescannersettings (
    scannerid, calibrationfirstx, calibrationfirsty, calibrationsecondx, calibrationsecondy, updatedat, traceid)
VALUES ('LINE-LIDAR-01', -200, 50, 200, 50, CURRENT_TIMESTAMP, 'test-machine-seed')
ON CONFLICT (scannerid) DO NOTHING;

-- rollercalibration 不在此新增：請執行 POST /api/calibration/line/roller，或從舊庫匯入。

COMMIT;
