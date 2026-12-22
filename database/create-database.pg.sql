-- =============================================================================
-- 建立開發用帳號與資料庫（以 postgres 管理者連到 postgres 資料庫執行；可重複執行）
--   psql -U postgres -d postgres -v ON_ERROR_STOP=1 -v app_password=dev -f create-database.pg.sql
-- threedscan       開發用
-- threedscan_test  迴歸測試用（測試會寫入資料，名稱必須以 _test 結尾）
-- 正式環境（k3s）請依 deploy/k3s/README.md，不要用本檔。
-- =============================================================================
SELECT format('CREATE ROLE threedscan LOGIN PASSWORD %L', :'app_password')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'threedscan') \gexec

SELECT format('CREATE DATABASE %I OWNER threedscan ENCODING ''UTF8'' TEMPLATE template0', name)
FROM (VALUES ('threedscan'), ('threedscan_test')) AS d (name)
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = d.name) \gexec
