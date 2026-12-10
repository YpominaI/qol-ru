namespace ServiceLib.Manager;

public class ProfileExManager
{
    private static readonly Lazy<ProfileExManager> _instance = new(() => new());
    private Dictionary<string, ProfileExItem> _profilesById = new(StringComparer.Ordinal);
    private readonly Lock _profileLock = new();
    private readonly HashSet<string> _dirtyIds = [];
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private int? _maxSort;
    public static ProfileExManager Instance => _instance.Value;
    private static readonly string _tag = "ProfileExHandler";

    public ProfileExManager()
    {
        //Init();
    }

    public async Task Init()
    {
        await _saveGate.WaitAsync();
        try
        {
            await InitData();
        }
        finally
        {
            _saveGate.Release();
        }
    }

    public Task<ProfileExItem[]> GetProfileExs()
    {
        lock (_profileLock)
        {
            return Task.FromResult(_profilesById.Values.Select(CopyProfileEx).ToArray());
        }
    }

    private async Task InitData()
    {
        await SQLiteHelper.Instance.ExecuteAsync("delete from ProfileExItem where indexId is null or indexId not in (select indexId from ProfileItem)");

        var profiles = await SQLiteHelper.Instance.TableAsync<ProfileExItem>().ToListAsync();
        lock (_profileLock)
        {
            var loaded = profiles.ToDictionary(item => item.IndexId, StringComparer.Ordinal);
            // Measurements may complete while the database is being read.
            _dirtyIds.RemoveWhere(id => !_profilesById.ContainsKey(id));
            foreach (var id in _dirtyIds)
            {
                loaded[id] = _profilesById[id];
            }
            _profilesById = loaded;
            _maxSort = null;
        }
    }

    private ProfileExItem GetOrAddProfileEx(string indexId)
    {
        if (_profilesById.TryGetValue(indexId, out var item))
        {
            return item;
        }

        item = new ProfileExItem { IndexId = indexId, Message = string.Empty };
        _profilesById.Add(indexId, item);
        if (_maxSort is < 0)
        {
            _maxSort = 0;
        }
        return item;
    }

    private static ProfileExItem CopyProfileEx(ProfileExItem item) => new()
    {
        IndexId = item.IndexId,
        Delay = item.Delay,
        Speed = item.Speed,
        Sort = item.Sort,
        Message = item.Message,
        IpInfo = item.IpInfo,
    };

    public async Task ClearAll()
    {
        await _saveGate.WaitAsync();
        try
        {
            await SQLiteHelper.Instance.ExecuteAsync("delete from ProfileExItem");
            lock (_profileLock)
            {
                _profilesById.Clear();
                _dirtyIds.Clear();
                _maxSort = null;
            }
        }
        finally
        {
            _saveGate.Release();
        }
    }

    public async Task SaveTo()
    {
        await _saveGate.WaitAsync();
        ProfileExItem[] pending = [];
        try
        {
            lock (_profileLock)
            {
                var snapshots = new List<ProfileExItem>(_dirtyIds.Count);
                foreach (var id in _dirtyIds)
                {
                    if (_profilesById.TryGetValue(id, out var item))
                    {
                        snapshots.Add(CopyProfileEx(item));
                    }
                }
                pending = snapshots.ToArray();
                _dirtyIds.Clear();
            }
            if (pending.Length > 0)
            {
                await SQLiteHelper.Instance.RunInTransactionAsync(db =>
                {
                    foreach (var item in pending)
                    {
                        db.InsertOrReplace(item);
                    }
                });
            }
        }
        catch (Exception ex)
        {
            lock (_profileLock)
            {
                _dirtyIds.UnionWith(pending.Select(item => item.IndexId));
            }
            Logging.SaveLog(_tag, ex);
        }
        finally
        {
            _saveGate.Release();
        }
    }

    private void UpdateProfileEx(string indexId, Action<ProfileExItem> update)
    {
        if (indexId.IsNullOrEmpty())
        {
            return;
        }
        lock (_profileLock)
        {
            update(GetOrAddProfileEx(indexId));
            _dirtyIds.Add(indexId);
        }
    }

    public void SetTestDelay(string indexId, int delay) => UpdateProfileEx(indexId, item => item.Delay = delay);
    public void SetTestSpeed(string indexId, decimal speed) => UpdateProfileEx(indexId, item => item.Speed = speed);
    public void SetTestMessage(string indexId, string message) => UpdateProfileEx(indexId, item => item.Message = message);
    public void SetTestIpInfo(string indexId, string ipInfo) => UpdateProfileEx(indexId, item => item.IpInfo = ipInfo);
    public void SetSort(string indexId, int sort)
    {
        UpdateProfileEx(indexId, item =>
        {
            if (_maxSort is int maxSort)
            {
                // Recompute only if the previous maximum may have decreased.
                _maxSort = item.Sort == maxSort && sort < maxSort ? null : Math.Max(maxSort, sort);
            }
            item.Sort = sort;
        });
    }

    public int GetSort(string? indexId)
    {
        lock (_profileLock)
        {
            return indexId is not null && _profilesById.TryGetValue(indexId, out var item) ? item.Sort : 0;
        }
    }

    public int GetMaxSort()
    {
        lock (_profileLock)
        {
            return _maxSort ??= _profilesById.Count == 0 ? 0 : _profilesById.Values.Max(item => item.Sort);
        }
    }
}
