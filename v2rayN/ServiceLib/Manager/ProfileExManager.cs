namespace ServiceLib.Manager;

public class ProfileExManager
{
    private static readonly Lazy<ProfileExManager> _instance = new(() => new());
    private ConcurrentBag<ProfileExItem> _lstProfileEx = [];
    private readonly Lock _profileLock = new();
    private readonly HashSet<string> _dirtyIds = [];
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    public static ProfileExManager Instance => _instance.Value;
    private static readonly string _tag = "ProfileExHandler";

    public ProfileExManager()
    {
        //Init();
    }

    public async Task Init()
    {
        await InitData();
    }

    public async Task<ConcurrentBag<ProfileExItem>> GetProfileExs()
    {
        return await Task.FromResult(_lstProfileEx);
    }

    private async Task InitData()
    {
        await SQLiteHelper.Instance.ExecuteAsync($"delete from ProfileExItem where indexId not in ( select indexId from ProfileItem )");

        _lstProfileEx = new(await SQLiteHelper.Instance.TableAsync<ProfileExItem>().ToListAsync());
    }

    private ProfileExItem AddProfileEx(string indexId)
    {
        var profileEx = new ProfileExItem()
        {
            IndexId = indexId,
            Delay = 0,
            Speed = 0,
            Sort = 0,
            Message = string.Empty
        };
        _lstProfileEx.Add(profileEx);
        return profileEx;
    }

    private ProfileExItem GetProfileExItem(string? indexId)
    {
        return _lstProfileEx.FirstOrDefault(t => t.IndexId == indexId) ?? AddProfileEx(indexId);
    }

    public async Task ClearAll()
    {
        await _saveGate.WaitAsync();
        try
        {
            await SQLiteHelper.Instance.ExecuteAsync("delete from ProfileExItem");
            lock (_profileLock)
            {
                _lstProfileEx = [];
                _dirtyIds.Clear();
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
                pending = _lstProfileEx.Where(item => _dirtyIds.Contains(item.IndexId))
                    .Select(item => new ProfileExItem
                    {
                        IndexId = item.IndexId,
                        Delay = item.Delay,
                        Speed = item.Speed,
                        Sort = item.Sort,
                        Message = item.Message,
                        IpInfo = item.IpInfo,
                    }).ToArray();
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
            update(GetProfileExItem(indexId));
            _dirtyIds.Add(indexId);
        }
    }

    public void SetTestDelay(string indexId, int delay) => UpdateProfileEx(indexId, item => item.Delay = delay);
    public void SetTestSpeed(string indexId, decimal speed) => UpdateProfileEx(indexId, item => item.Speed = speed);
    public void SetTestMessage(string indexId, string message) => UpdateProfileEx(indexId, item => item.Message = message);
    public void SetTestIpInfo(string indexId, string ipInfo) => UpdateProfileEx(indexId, item => item.IpInfo = ipInfo);
    public void SetSort(string indexId, int sort) => UpdateProfileEx(indexId, item => item.Sort = sort);

    public int GetSort(string indexId)
    {
        var profileEx = _lstProfileEx.FirstOrDefault(t => t.IndexId == indexId);
        if (profileEx == null)
        {
            return 0;
        }
        return profileEx.Sort;
    }

    public int GetMaxSort()
    {
        if (_lstProfileEx.Count <= 0)
        {
            return 0;
        }
        return _lstProfileEx.Max(t => t?.Sort ?? 0);
    }
}
