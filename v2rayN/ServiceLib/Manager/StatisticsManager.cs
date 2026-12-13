namespace ServiceLib.Manager;

public class StatisticsManager
{
    private static readonly Lazy<StatisticsManager> instance = new(() => new());
    public static StatisticsManager Instance => instance.Value;

    private Config _config;
    private readonly ConcurrentDictionary<string, ServerStatItem> _stats = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private Func<ServerSpeedItem, Task>? _updateFunc;

    private StatisticsXrayService? _statisticsXray;
    private StatisticsSingboxService? _statisticsSingbox;
    private static readonly string _tag = "StatisticsHandler";
    public List<ServerStatItem> ServerStat => [.. _stats.Values];

    internal bool HasServerStat(string indexId) => _stats.ContainsKey(indexId);

    public async Task Init(Config config, Func<ServerSpeedItem, Task> updateFunc)
    {
        _config = config;
        _updateFunc = updateFunc;
        if (config.GuiItem.EnableStatistics || _config.GuiItem.DisplayRealTimeSpeed)
        {
            await WriteAsync(InitData);

            _statisticsXray = new StatisticsXrayService(config, UpdateServerStatHandler);
            _statisticsSingbox = new StatisticsSingboxService(config, UpdateServerStatHandler);
        }
    }

    public void Close()
    {
        try
        {
            _statisticsXray?.Close();
            _statisticsSingbox?.Close();
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
        }
    }

    // Keep SQLite writes and their in-memory results ordered across both cores and subscription refreshes.
    private async Task WriteAsync(Func<Task> write)
    {
        await _writeGate.WaitAsync();
        try
        {
            await write();
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public Task ClearAllServerStatistics() => WriteAsync(async () =>
    {
        await SQLiteHelper.Instance.ExecuteAsync("delete from ServerStatItem");
        _stats.Clear();
    });

    public async Task SaveTo()
    {
        try
        {
            if (!_stats.IsEmpty)
            {
                await WriteAsync(() => SQLiteHelper.Instance.UpdateAllAsync(_stats.Values));
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
        }
    }

    internal Task CloneServerStatItems(IEnumerable<(string? Source, string Target)> matches) => WriteAsync(async () =>
    {
        List<ServerStatItem> copies = [];
        foreach (var (source, target) in matches)
        {
            if (source == null || source == target || !_stats.TryGetValue(source, out var previous))
            {
                continue;
            }
            // The new active profile may already have received traffic before the refresh finished.
            _stats.TryGetValue(target, out var current);
            var date = Math.Max(previous.DateNow, current?.DateNow ?? 0);
            copies.Add(new ServerStatItem
            {
                IndexId = target,
                DateNow = date,
                TodayUp = (previous.DateNow == date ? previous.TodayUp : 0) + (current?.DateNow == date ? current.TodayUp : 0),
                TodayDown = (previous.DateNow == date ? previous.TodayDown : 0) + (current?.DateNow == date ? current.TodayDown : 0),
                TotalUp = previous.TotalUp + (current?.TotalUp ?? 0),
                TotalDown = previous.TotalDown + (current?.TotalDown ?? 0),
            });
        }
        if (copies.Count == 0)
        {
            return;
        }
        await SQLiteHelper.Instance.RunInTransactionAsync(db =>
        {
            foreach (var copy in copies)
            {
                db.InsertOrReplace(copy);
            }
        });
        foreach (var copy in copies)
        {
            _stats[copy.IndexId] = copy;
        }
    });

    private async Task InitData()
    {
        await SQLiteHelper.Instance.ExecuteAsync($"delete from ServerStatItem where indexId not in ( select indexId from ProfileItem )");

        var ticks = DateTime.Now.Date.Ticks;
        await SQLiteHelper.Instance.ExecuteAsync($"update ServerStatItem set todayUp = 0,todayDown=0,dateNow={ticks} where dateNow<>{ticks}");

        var stats = await SQLiteHelper.Instance.TableAsync<ServerStatItem>().ToListAsync();
        _stats.Clear();
        foreach (var stat in stats)
        {
            if (stat.IndexId != null)
            {
                _stats[stat.IndexId] = stat;
            }
        }
    }

    private async Task UpdateServerStatHandler(ServerSpeedItem server)
    {
        await UpdateServerStat(server);
    }

    internal async Task UpdateServerStat(ServerSpeedItem server)
    {
        var indexId = _config.IndexId ?? string.Empty;
        await WriteAsync(async () =>
        {
            var today = DateTime.Today.Ticks;
            var exists = _stats.TryGetValue(indexId, out var previous);
            var stat = new ServerStatItem
            {
                IndexId = indexId,
                DateNow = today,
                TodayUp = (previous?.DateNow == today ? previous.TodayUp : 0) + server.ProxyUp,
                TodayDown = (previous?.DateNow == today ? previous.TodayDown : 0) + server.ProxyDown,
                TotalUp = (previous?.TotalUp ?? 0) + server.ProxyUp,
                TotalDown = (previous?.TotalDown ?? 0) + server.ProxyDown,
            };
            if (!exists)
            {
                await SQLiteHelper.Instance.ReplaceAsync(stat);
            }
            _stats[indexId] = stat;

            server.IndexId = indexId;
            server.TodayUp = stat.TodayUp;
            server.TodayDown = stat.TodayDown;
            server.TotalUp = stat.TotalUp;
            server.TotalDown = stat.TotalDown;
        });
        await _updateFunc?.Invoke(server);
    }
}
