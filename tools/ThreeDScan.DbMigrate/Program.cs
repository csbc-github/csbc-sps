using Microsoft.Data.SqlClient;
using Npgsql;

// 舊 SQL Server → PostgreSQL 一次性搬移。用法見 README.md。
const string SeedTraceId = "test-machine-seed";
var apply = args.Contains("--apply");
var overwrite = args.Contains("--overwrite");
var unknown = args.Except(["--apply", "--overwrite"]).ToArray();
if (unknown.Length > 0)
{
    Console.Error.WriteLine("不支援的參數：" + string.Join(' ', unknown));
    return 2;
}

// Key：判斷「同一列」的欄位。歷程表的 id 由目標重新編號，改以內容判斷，重跑才不會重複。
Table[] tables =
[
    new("CompensationHistory", ["ScannerId", "CalibratedAt", "TraceId"],
        ["OffsetX", "OffsetY", "OffsetZ", "Rmse", "MachineArea", "Operator"], History: true),
    new("ScannerConfig", ["ScannerId"],
        ["RefPatternX", "RefPatternY", "RefSphereX", "RefSphereY", "ContentsFolder", "UpdatedAt", "UpdatedBy", "TraceId",
         "ExpectedBallDiameter", "DiameterTolerance", "MaxDiameterError", "BallCount", "DatumPlaneEnabled",
         "DatumPlaneCenterX", "DatumPlaneCenterY", "DatumPlaneWidth", "DatumPlaneHeight", "DatumPlaneAngle"]),
    new("ScannerProgramSettings", ["ScannerId", "ProgramNo"],
        ["SettingsBlob", "SettingsHash", "UpdatedAt", "UpdatedBy", "TraceId", "Source"]),
    new("ScannerProgramGroupName", ["ScannerId", "ProgramNo"], ["DisplayName", "UpdatedAt", "UpdatedBy"]),
    new("LineScannerSettings", ["ScannerId"],
        ["CalibrationFirstX", "CalibrationFirstY", "CalibrationSecondX", "CalibrationSecondY",
         "RoiXMin", "RoiXMax", "RoiYMin", "RoiYMax", "UpdatedAt", "TraceId"]),
    new("RollerCalibration", ["ScannerId"], ["ZDistance", "CalibratedAt", "TraceId"]),
    new("JobThickness", ["JobId"],
        ["ThicknessA", "ThicknessB", "ThicknessAOnLowFlange", "ScannerId", "MeasuredAt", "TraceId"]),
    new("SystemConfig", ["ConfigKey"], ["ConfigValue", "UpdatedAt"]),
];

await using var source = new SqlConnection(Env("SOURCE_MSSQL"));
await using var target = new NpgsqlConnection(Env("TARGET_PG"));
await source.OpenAsync();
await target.OpenAsync();
Console.WriteLine($"來源：{source.DataSource}／{source.Database}");
Console.WriteLine($"目標：{target.Host}:{target.Port}／{target.Database}");
Console.WriteLine(apply ? "模式：寫入" : "模式：試跑（不寫入；確認後加 --apply）");
Console.WriteLine();

// 全部表在同一個交易；任何一列失敗就整批復原。試跑也實際執行一次再復原，數字才準確。
await using var tx = await target.BeginTransactionAsync();
var scannerIds = new HashSet<string>(StringComparer.Ordinal);
foreach (var table in tables)
{
    if (!await SourceExistsAsync(table.Name))
    {
        Console.WriteLine($"{table.Name,-26} 來源沒有這張表，略過");
        continue;
    }

    string[] columns = [.. table.Key, .. table.Values];
    int read = 0, inserted = 0, updated = 0, kept = 0;
    await using var select = new SqlCommand(
        $"SELECT {string.Join(", ", columns.Select(c => $"[{c}]"))} FROM dbo.[{table.Name}]{(table.History ? " ORDER BY [Id]" : "")}", source);
    await using var reader = await select.ExecuteReaderAsync();
    while (await reader.ReadAsync())
    {
        read++;
        var row = columns.Select((c, i) => (Name: c, Value: Convert(reader.GetValue(i)))).ToArray();
        foreach (var (name, value) in row)
        {
            if (name == "ScannerId")
            {
                scannerIds.Add((string)value);
            }
        }

        switch (await WriteAsync(table, columns, row.Select(x => x.Value).ToArray()))
        {
            case true: inserted++; break;
            case false: updated++; break;
            default: kept++; break;
        }
    }

    Console.WriteLine($"{table.Name,-26} 來源 {read,5}｜新增 {inserted,5}｜覆寫 {updated,5}｜目標已有、保留 {kept,5}");
}

var mixed = scannerIds.GroupBy(x => x.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToArray();
foreach (var group in mixed)
{
    Console.WriteLine($"警告：ScannerId 寫法不一致，PostgreSQL 會視為不同掃描器：{string.Join("、", group.Select(x => $"「{x}」"))}");
}

Console.WriteLine("掃描器：" + string.Join("、", scannerIds.Order()) + "（請確認與 appsettings 的鍵名大小寫相同）");
if (apply)
{
    await tx.CommitAsync();
    Console.WriteLine("已寫入。");
}
else
{
    await tx.RollbackAsync();
    Console.WriteLine("試跑結束，未寫入任何資料。");
}

return 0;

static string Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
    ? value
    : throw new InvalidOperationException($"請設定環境變數 {name}。");

// timestamptz 只接受 UTC；TINYINT 對應 smallint。
static object Convert(object value) => value switch
{
    DateTimeOffset time => time.ToUniversalTime(),
    byte number => (short)number,
    _ => value,
};

async Task<bool> SourceExistsAsync(string table)
{
    await using var command = new SqlCommand("SELECT OBJECT_ID(@name, N'U')", source);
    command.Parameters.AddWithValue("@name", "dbo." + table);
    return await command.ExecuteScalarAsync() is int;
}

// 回傳 true=新增、false=覆寫、null=保留目標原值。
async Task<bool?> WriteAsync(Table table, string[] columns, object[] values)
{
    var name = table.Name.ToLowerInvariant();
    var match = string.Join(" AND ", table.Key.Select((k, i) => $"{k.ToLowerInvariant()} = @p{i}"));
    var inserted = await ExecuteAsync(
        $"INSERT INTO {name} ({string.Join(", ", columns).ToLowerInvariant()}) " +
        $"SELECT {string.Join(", ", columns.Select((_, i) => "@p" + i))} " +
        $"WHERE NOT EXISTS (SELECT 1 FROM {name} WHERE {match})", values);
    if (inserted > 0)
    {
        return true;
    }

    if (table.History)
    {
        return null;
    }

    // 種子佔位值一律以舊庫取代；其他既有資料要 --overwrite 才覆寫。
    var replaceSeed = table.Values.Contains("TraceId") ? $" AND traceid = '{SeedTraceId}'" : " AND false";
    var set = string.Join(", ", table.Values.Select((v, i) => $"{v.ToLowerInvariant()} = @p{table.Key.Length + i}"));
    var updated = await ExecuteAsync($"UPDATE {name} SET {set} WHERE {match}{(overwrite ? "" : replaceSeed)}", values);
    return updated > 0 ? false : null;
}

async Task<int> ExecuteAsync(string sql, object[] values)
{
    await using var command = new NpgsqlCommand(sql, target, tx);
    for (var i = 0; i < values.Length; i++)
    {
        command.Parameters.AddWithValue("p" + i, values[i]);
    }

    return await command.ExecuteNonQueryAsync();
}

internal sealed record Table(string Name, string[] Key, string[] Values, bool History = false);
