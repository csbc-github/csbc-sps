using Dapper;
using Microsoft.Extensions.Configuration;
using Npgsql;
using ThreeDScan.Domain.Abstractions;
using ThreeDScan.Domain.Models;
using ThreeDScan.Infrastructure.Repositories;
using ThreeDScan.Infrastructure.Repositories.Common;

var cs = Environment.GetEnvironmentVariable("THREEDSCAN_TEST_PG")
    ?? throw new InvalidOperationException("請設定 THREEDSCAN_TEST_PG，見 README.md。");
if (new NpgsqlConnectionStringBuilder(cs).Database?.EndsWith("_test", StringComparison.Ordinal) != true)
{
    throw new InvalidOperationException("測試會寫入資料，資料庫名稱必須以 _test 結尾。");
}

var factory = new NpgsqlConnectionFactory(cs);
var run = Guid.NewGuid().ToString("N")[..12];
var scanner = "S-" + run;
// PostgreSQL 精度為微秒；刻意使用非 UTC、也非本機的時差。
var time = new DateTimeOffset(2026, 1, 22, 9, 30, 15, 123, TimeSpan.FromHours(-5));
var passed = 0;

await Check("補償歷程：新增、取最新、null 欄位、時差", async () =>
{
    var repo = new CompensationRepository(factory);
    True(!await repo.HasAsync(scanner) && await repo.GetLatestAsync(scanner) is null);
    await repo.AppendAsync(new() { ScannerId = scanner, OffsetX = 2, CalibratedAt = time, MachineArea = "A", Operator = "王", TraceId = "t2" });
    await repo.AppendAsync(new() { ScannerId = scanner, OffsetX = 1, CalibratedAt = time.AddDays(-1), MachineArea = "A" });
    var row = await repo.GetLatestAsync(scanner);
    True(await repo.HasAsync(scanner));
    True(row is { OffsetX: 2, Operator: "王", TraceId: "t2" });
    Equal(time, row!.CalibratedAt);
    Equal(TimeZoneInfo.Local.GetUtcOffset(time), row.CalibratedAt.Offset);
});

await Check("儀器校正任務：建立、待處理清單、完成、逾期", async () =>
{
    var repo = new InstrumentCalibrationTaskRepository(factory);
    foreach (var id in new[] { "a" + run, "b" + run })
    {
        await repo.CreateAsync(new()
        {
            TaskId = id, ScannerId = scanner, Status = InstrumentCalibrationTaskRecord.StatusPending,
            CreatedAt = time, UpdatedAt = time, ExpiresAt = time.AddHours(1), BallCount = 3, ScannerToFloorZ = 1.5, FrameJson = "{}",
        });
    }

    True((await repo.ListPendingAsync()).Count(x => x.ScannerId == scanner) == 2);
    await repo.CompleteAsync("a" + run);
    await repo.ExpireAsync("b" + run);
    await repo.CompleteAsync("missing" + run);
    var done = await repo.GetAsync("a" + run);
    True(done is { Status: "Completed", BallCount: 3, ScannerToFloorZ: 1.5, FrameJson: "{}", TraceIdSeq1: null });
    Equal(time.AddHours(1), done!.ExpiresAt);
    True(done.UpdatedAt > time);
    Equal("Expired", (await repo.GetAsync("b" + run))!.Status);
    True((await repo.ListPendingAsync()).All(x => x.ScannerId != scanner));
});

await Check("工單厚度：Trim、新增後更新、區分大小寫", async () =>
{
    var repo = new JobThicknessRepository(factory);
    await repo.UpsertAsync(new() { JobId = $" J{run} ", ThicknessA = 9, ThicknessB = 10, ScannerId = scanner, MeasuredAt = time });
    await repo.UpsertAsync(new() { JobId = "J" + run, ThicknessA = 11, ThicknessB = 12, ThicknessAOnLowFlange = true, ScannerId = scanner, MeasuredAt = time });
    True(await repo.GetByJobIdAsync($" J{run}") is { ThicknessA: 11, ThicknessB: 12, ThicknessAOnLowFlange: true });
    True(await repo.GetByJobIdAsync("j" + run) is null && await repo.GetByJobIdAsync(" ") is null);
});

await Check("線掃描設定：可清空 ROI", async () =>
{
    var repo = new LineScannerSettingsRepository(factory);
    var record = new LineScannerSettingsRecord { ScannerId = scanner, CalibrationFirstX = -1, RoiXMin = 5, UpdatedAt = time };
    await repo.SaveAsync(record);
    Equal(5d, (await repo.GetAsync(scanner))!.RoiXMin);
    record.RoiXMin = null;
    await repo.SaveAsync(record);
    True(await repo.GetAsync($" {scanner} ") is { RoiXMin: null, CalibrationFirstX: -1 });
});

await Check("滾輪校正：讀取", async () =>
{
    var repo = new RollerCalibrationRepository(factory);
    True(await repo.GetAsync(scanner) is null);
    await using var conn = factory.CreateConnection();
    await conn.ExecuteAsync("INSERT INTO rollercalibration VALUES (@scanner, 12.5, @time, 't')", new { scanner, time });
    var row = await repo.GetAsync(scanner);
    Equal(12.5, row!.ZDistance);
    Equal(time, row.CalibratedAt);
});

await Check("掃描器設定：更新時 null 量測參數保留原值", async () =>
{
    var repo = new ScannerConfigRepository(factory);
    await repo.UpsertAsync(new() { ScannerId = scanner, ContentsFolder = @"D:\a", UpdatedAt = time, UpdatedBy = "u", ExpectedBallDiameter = 25.4, BallCount = 3, DatumPlaneEnabled = true });
    await repo.UpsertAsync(new() { ScannerId = scanner, ContentsFolder = @"D:\b", UpdatedAt = time, RefPatternX = 7, BallCount = 4 });
    True(await repo.GetAsync(scanner) is
    { ContentsFolder: @"D:\b", RefPatternX: 7, UpdatedBy: null, ExpectedBallDiameter: 25.4, BallCount: 4, DatumPlaneEnabled: true, DatumPlaneAngle: null });
});

await Check("拍攝群組：併發補建預設值、改名", async () =>
{
    var repo = new ScannerProgramGroupRepository(factory);
    await repo.UpdateDisplayNameAsync(scanner, 2, " 自訂 ", null);
    var all = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => repo.GetOrCreateAsync(scanner)));
    foreach (var list in all)
    {
        True(list.Select(x => (int)x.ProgramNo).SequenceEqual(Enumerable.Range(0, ScannerProgramGroupDefaults.GroupCount)));
        Equal("自訂", list[2].DisplayName);
        Equal(ScannerProgramGroupDefaults.DisplayNameFor(0), list[0].DisplayName);
    }
});

await Check("拍攝參數：Blob 往返、歷程、失敗時整筆復原", async () =>
{
    var repo = new ScannerProgramSettingsRepository(factory);
    True(await repo.GetBlobAsync(scanner, 1) is null);
    await repo.UpsertWithHistoryAsync(scanner, 1, [0, 1, 255], "api", "u", "t");
    await repo.UpsertWithHistoryAsync(scanner, 1, [9, 0], "api", null, "t");
    True((await repo.GetBlobAsync(scanner, 1))!.SequenceEqual(new byte[] { 9, 0 }));
    // source 超過欄位長度會寫入失敗，不應留下歷程。
    await Throws<PostgresException>(() => repo.UpsertWithHistoryAsync(scanner, 1, [1], new string('x', 21), null, "t"));
    await using var conn = factory.CreateConnection();
    Equal(2L, await conn.ExecuteScalarAsync<long>("SELECT count(*) FROM scannerprogramsettingshistory WHERE scannerid = @scanner", new { scanner }));
});

await Check("系統設定：預設值不覆寫、Set 覆寫", async () =>
{
    var repo = new SystemConfigRepository(factory);
    True(await repo.GetAsync(run) is null);
    await repo.EnsureMissingAsync(run, "a");
    await repo.EnsureMissingAsync(run, "b");
    Equal("a", await repo.GetAsync(run));
    await repo.SetAsync(run, "c");
    Equal("c", await repo.GetAsync(run));
});

await Check("操作紀錄與呼叫紀錄：寫入", async () =>
{
    await new OperationLogRepository(factory).AppendAsync(new() { Timestamp = time, TraceId = run, ClientId = "台船", Action = "X", Result = "OK" });
    await new ScanCallLogRepository(factory).AppendAsync(new() { Timestamp = time, TraceId = run, Action = "X", Success = true, Seq = 2, RequestJson = "{\"a\":\"\\u0000\"}" });
    await using var conn = factory.CreateConnection();
    Equal(time, await conn.QuerySingleAsync<DateTimeOffset>("SELECT timestamp FROM operationlog WHERE traceid = @run", new { run }));
    True(await conn.QuerySingleAsync<bool>("SELECT success AND seq = 2 AND scannerid IS NULL FROM scancalllog WHERE traceid = @run", new { run }));
});

await Check("掃描任務：建立、重複、更新、補建、重啟復原、取消", async () =>
{
    var root = Path.Combine(Path.GetTempPath(), "tds-repo-" + run);
    try
    {
        var repo = new ScanTaskRepository(factory, new ScanTaskGate(), new Storage(root), new ConfigurationBuilder().Build());
        TaskDocument Doc(string id) => new() { TaskId = id, Kind = "Line", ScannerId = scanner, CreatedAt = time, CallbackNextAttemptAt = time };
        string a = "a" + run, b = "b" + run;
        await repo.CreateAsync(Doc(a));
        await Throws<InvalidOperationException>(() => repo.CreateAsync(Doc(a)));
        await repo.UpdateAsync(a, d => { d.Status = "Completed"; d.CallbackAttempts = 2; d.CallbackNextAttemptAt = null; });

        // 只剩資料庫列時從 DocumentJson 讀回；資料庫列已存在時不可重複建立。
        Directory.Delete(repo.TaskDirectory(a), true);
        True(await repo.GetAsync(a, "Line") is { Status: "Completed", CallbackAttempts: 2, CallbackNextAttemptAt: null });
        await Throws<InvalidOperationException>(() => repo.CreateAsync(Doc(a)));

        // 只剩 task.json 時，更新要補建資料庫列。
        await repo.CreateAsync(Doc(b));
        await using (var conn = factory.CreateConnection())
        {
            await conn.ExecuteAsync("DELETE FROM scantask WHERE taskid = @b", new { b });
        }

        await repo.UpdateAsync(b, d => d.Phase = "P");
        var open = await repo.NonTerminalTaskIdsAsync();
        True(open.Contains(b) && !open.Contains(a) && (await repo.TaskIdsAsync()).Contains(a));
        True(await repo.RecoverAfterServiceRestartAsync() >= 1);
        Equal("SERVICE_RESTARTED", (await repo.GetAsync(b)).Error!.Code);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Equal(0, (await repo.NonTerminalTaskIdsAsync(cts.Token)).Count);
    }
    finally
    {
        Directory.Delete(root, true);
    }
});

Console.WriteLine($"全部通過：{passed} 項");

async Task Check(string name, Func<Task> body)
{
    try
    {
        await body();
    }
    catch (Exception ex)
    {
        throw new Exception("FAIL " + name, ex);
    }

    passed++;
    Console.WriteLine("PASS " + name);
}

static void True(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string? text = null)
{
    if (!condition) throw new Exception("不成立：" + text);
}

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"預期 {expected}，實際 {actual}");
}

static async Task Throws<T>(Func<Task> body) where T : Exception
{
    try
    {
        await body();
    }
    catch (T)
    {
        return;
    }

    throw new Exception("預期拋出 " + typeof(T).Name);
}

internal sealed record Storage(string ExportRoot) : IStorageSettings
{
    public string ContentsRoot => ExportRoot;
}
