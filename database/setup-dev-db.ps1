<#
.SYNOPSIS
  建立本機開發用 PostgreSQL：帳號、資料庫、資料表、種子資料。可重複執行。
.PARAMETER Mode
  docker：用容器（預設）。local：用本機安裝的 PostgreSQL，會詢問 postgres 管理者密碼。
.PARAMETER Port
  本機連接埠，預設 5432。
.PARAMETER Password
  應用程式帳號 threedscan 的開發密碼，預設 dev。只供本機開發。
.PARAMETER Reset
  刪除並重建 threedscan 與 threedscan_test。資料會全部消失，執行前會要求確認。
.PARAMETER SetEnv
  把連線字串寫入使用者環境變數（ConnectionStrings__ThreeDScan、THREEDSCAN_TEST_PG）。
#>
param(
    [ValidateSet('docker', 'local')] [string] $Mode = 'docker',
    [int] $Port = 5432,
    [string] $Password = 'dev',
    [string] $Container = 'threedscan-pg',
    [string] $Image = 'postgres:17',
    [switch] $Reset,
    [switch] $Force,
    [switch] $SetEnv
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$databases = 'threedscan', 'threedscan_test'

function Stop-Setup([string] $Message) {
    Write-Host "錯誤：$Message" -ForegroundColor Red
    exit 1
}

# 兩種模式都在腳本所在位置，以相對檔名執行同一批 SQL。
function Invoke-Psql([string] $User, [string] $Database, [string[]] $Arguments) {
    $common = @('-X', '-q', '-v', 'ON_ERROR_STOP=1', '-U', $User, '-d', $Database)
    if ($Mode -eq 'docker') {
        & docker exec -w /tmp/threedscan-db -e PGOPTIONS=--client-min-messages=warning $Container psql @common @Arguments
    }
    else {
        $env:PGPASSWORD = if ($User -eq 'postgres') { $script:adminPassword } else { $Password }
        & $script:psql -h localhost -p $Port @common @Arguments
    }
    if ($LASTEXITCODE -ne 0) { Stop-Setup "psql 執行失敗（$User@$Database）：$Arguments" }
}

function Start-DockerDatabase {
    if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { Stop-Setup '找不到 docker。請先安裝 Docker Desktop，或改用 -Mode local。' }
    & docker version --format '{{.Server.Version}}' | Out-Null
    if ($LASTEXITCODE -ne 0) { Stop-Setup 'Docker 沒有啟動，請先開啟 Docker Desktop。' }

    if (& docker ps -a --filter "name=^$Container$" --format '{{.Names}}') {
        Write-Host "沿用既有容器 $Container"
        & docker start $Container | Out-Null
        if ($LASTEXITCODE -ne 0) { Stop-Setup "容器 $Container 無法啟動。" }
        $mapped = (& docker port $Container 5432/tcp | Select-Object -First 1) -replace '.*:', ''
        if ([int]$mapped -ne $Port) {
            Write-Host "既有容器使用連接埠 $mapped，改以它為準。" -ForegroundColor Yellow
            $script:Port = [int]$mapped
        }
    }
    else {
        Write-Host "建立容器 $Container（$Image，127.0.0.1:$Port）"
        & docker run -d --name $Container --restart unless-stopped `
            -e "POSTGRES_PASSWORD=$Password" -e TZ=Asia/Taipei `
            -p "127.0.0.1:${Port}:5432" -v "${Container}-data:/var/lib/postgresql/data" $Image | Out-Null
        if ($LASTEXITCODE -ne 0) {
            & docker rm $Container 2>&1 | Out-Null
            Stop-Setup "容器建立失敗。若連接埠 $Port 已被使用，請加 -Port 5433。"
        }
    }

    # 首次初始化會先啟動一次暫時伺服器，只有 TCP 連得上才代表真的就緒。
    foreach ($i in 1..60) {
        & docker exec $Container pg_isready -q -h 127.0.0.1 -U postgres
        if ($LASTEXITCODE -eq 0) { break }
        Start-Sleep -Seconds 1
    }
    if ($LASTEXITCODE -ne 0) { Stop-Setup "PostgreSQL 60 秒內沒有就緒，請看 docker logs $Container。" }

    & docker exec $Container mkdir -p /tmp/threedscan-db
    & docker cp "$PSScriptRoot/." "${Container}:/tmp/threedscan-db" 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { Stop-Setup 'SQL 腳本複製到容器失敗。' }
}

function Find-LocalPsql {
    $command = Get-Command psql -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    $installed = Get-ChildItem "$env:ProgramFiles\PostgreSQL\*\bin\psql.exe" -ErrorAction SilentlyContinue |
        Sort-Object { [int]($_.Directory.Parent.Name -replace '\D') } -Descending | Select-Object -First 1
    if (-not $installed) { Stop-Setup '找不到 psql。請先安裝 PostgreSQL 17，或改用預設的 Docker 模式。' }
    return $installed.FullName
}

Push-Location $PSScriptRoot
$previousPassword = $env:PGPASSWORD
$previousOptions = $env:PGOPTIONS
try {
    if ($Reset -and -not $Force) {
        $answer = Read-Host "將刪除本機的 $($databases -join '、')，資料無法復原。輸入 yes 繼續"
        if ($answer -ne 'yes') { Write-Host '已取消。'; exit 0 }
    }

    if ($Mode -eq 'docker') {
        Start-DockerDatabase
    }
    else {
        $script:psql = Find-LocalPsql
        Write-Host "使用 $script:psql（localhost:$Port）"
        $env:PGOPTIONS = '--client-min-messages=warning'
        $script:adminPassword = $env:PGADMINPASSWORD
        if (-not $script:adminPassword) {
            $secure = Read-Host 'postgres 管理者密碼' -AsSecureString
            $script:adminPassword = (New-Object Net.NetworkCredential('', $secure)).Password
        }
    }

    if ($Reset) {
        foreach ($database in $databases) {
            Write-Host "刪除 $database"
            Invoke-Psql postgres postgres @('-c', "DROP DATABASE IF EXISTS $database WITH (FORCE)")
        }
    }

    Write-Host '建立帳號與資料庫'
    Invoke-Psql postgres postgres @('-v', "app_password=$Password", '-f', 'create-database.pg.sql')
    foreach ($database in $databases) {
        Write-Host "建立資料表：$database"
        Invoke-Psql threedscan $database @('-f', 'schema-full-deploy.pg.sql')
    }
    Write-Host '寫入種子資料：threedscan'
    Invoke-Psql threedscan threedscan @('-f', 'seed-test-machine.pg.sql')
    Invoke-Psql threedscan threedscan @('-c', "SELECT count(*) AS 資料表數 FROM pg_tables WHERE schemaname = 'public'")

    $base = "Host=localhost;Port=$Port;Username=threedscan;Password=$Password"
    $variables = [ordered]@{
        ConnectionStrings__ThreeDScan = "$base;Database=threedscan"
        THREEDSCAN_TEST_PG            = "$base;Database=threedscan_test"
    }
    Write-Host '完成。連線字串：' -ForegroundColor Green
    foreach ($name in $variables.Keys) {
        if ($SetEnv) { [Environment]::SetEnvironmentVariable($name, $variables[$name], 'User') }
        Write-Host "`$env:$name = '$($variables[$name])'"
    }
    if ($SetEnv) { Write-Host '已寫入使用者環境變數，請重新開啟 Visual Studio 與終端機。' -ForegroundColor Yellow }
    else { Write-Host '加上 -SetEnv 可直接寫入使用者環境變數。' }
}
finally {
    $env:PGPASSWORD = $previousPassword
    $env:PGOPTIONS = $previousOptions
    Pop-Location
}
