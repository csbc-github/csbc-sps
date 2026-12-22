# Repository 迴歸測試（PostgreSQL）

對真實的 PostgreSQL 執行全部 Dapper repository。測試會寫入資料，因此資料庫名稱必須以 `_test` 結尾，否則拒絕執行。

```bash
docker run -d --rm --name tds-pg-test -e POSTGRES_USER=threedscan -e POSTGRES_PASSWORD=test \
  -e POSTGRES_DB=threedscan_test -p 127.0.0.1:55432:5432 postgres:17-alpine
docker exec -i tds-pg-test psql -U threedscan -d threedscan_test -v ON_ERROR_STOP=1 < database/schema-full-deploy.pg.sql
export THREEDSCAN_TEST_PG="Host=127.0.0.1;Port=55432;Database=threedscan_test;Username=threedscan;Password=test"
dotnet run --project tests/ThreeDScan.Repository.Regression -c Release
docker stop tds-pg-test
```
