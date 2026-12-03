using System.Security.Cryptography;
using System.Text;

namespace ServiceLib.Manager;

public static class NodeCheckHistoryManager
{
    public const int MaxRecentChecks = 1000;
    private const int FormatVersion = 1;
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static string GetKey(ProfileItem profile)
    {
        var identity = profile.IsComplex() || profile.ConfigType == EConfigType.Outbound
            ? JsonUtils.Serialize(new { profile.ConfigType, profile.IndexId })
            : JsonUtils.Serialize(new
            {
                profile.ConfigType,
                Address = IPAddress.TryParse(profile.Address, out var address)
                    ? address.ToString()
                    : profile.Address?.Trim().ToLowerInvariant(),
                profile.Port,
                Network = profile.GetNetwork(),
                Transport = profile.GetTransportExtra(),
                Sni = profile.Sni?.Trim().ToLowerInvariant() ?? string.Empty,
                profile.StreamSecurity,
                profile.Alpn,
                profile.Fingerprint,
                Protocol = profile.GetProtocolExtra(),
                profile.PublicKey,
                profile.ShortId,
                profile.Username,
                Password = Guid.TryParse(profile.Password, out var uuid) ? uuid.ToString() : profile.Password,
            });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }

    internal static async Task<Dictionary<string, NodeCheckSummary>> RecordRunAsync(
        IEnumerable<(ProfileItem Profile, int? Delay)> results, int recentCount)
    {
        await Gate.WaitAsync();
        try
        {
            Dictionary<string, NodeCheckSummary> summaries = [];
            await SQLiteHelper.Instance.RunInTransactionAsync(db => summaries = RecordRun(db, results, recentCount));
            return summaries;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(NodeCheckHistoryManager), ex);
            return [];
        }
        finally
        {
            Gate.Release();
        }
    }

    internal static Dictionary<string, NodeCheckSummary> RecordRun(
        SQLiteConnection db, IEnumerable<(ProfileItem Profile, int? Delay)> results, int recentCount)
    {
        EnsureFormat(db);
        var summaries = new Dictionary<string, NodeCheckSummary>();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var group in results.Where(result => result.Delay.HasValue).GroupBy(result => GetKey(result.Profile)))
        {
            // A measured failure takes precedence over all successful delays.
            var delay = group.Min(result => result.Delay!.Value);
            var history = db.Find<NodeCheckHistory>(group.Key) ?? new NodeCheckHistory { Key = group.Key };
            history.Attempts++;
            if (delay >= 0)
            {
                history.Successes++;
                history.LastSuccess = now;
            }

            var delays = JsonUtils.Deserialize<List<int>>(history.RecentDelays) ?? [];
            delays.Add(delay);
            history.RecentDelays = JsonUtils.Serialize(delays.TakeLast(MaxRecentChecks));
            db.InsertOrReplace(history);
            summaries.Add(group.Key, Summarize(history, recentCount));
        }
        return summaries;
    }

    internal static void EnsureFormat(SQLiteConnection db)
    {
        db.Execute("CREATE TABLE IF NOT EXISTS NodeCheckHistoryFormat (Id INTEGER PRIMARY KEY, Version INTEGER NOT NULL)");
        if (db.ExecuteScalar<int>("SELECT Version FROM NodeCheckHistoryFormat WHERE Id = 1") >= FormatVersion)
        {
            return;
        }

        db.DeleteAll<NodeCheckHistory>();
        db.Execute("INSERT OR REPLACE INTO NodeCheckHistoryFormat (Id, Version) VALUES (1, ?)", FormatVersion);
    }

    public static async Task<Dictionary<string, (string Key, NodeCheckSummary? Summary)>> LoadAsync(SpeedTestItem settings)
    {
        await Gate.WaitAsync();
        try
        {
            var db = SQLiteHelper.Instance;
            await db.RunInTransactionAsync(EnsureFormat);
            var history = await db.TableAsync<NodeCheckHistory>().ToListAsync();
            var profiles = await db.TableAsync<ProfileItem>().ToListAsync();
            var keys = profiles.ToDictionary(profile => profile.IndexId, GetKey);
            var present = keys.Values.ToHashSet();
            var now = DateTimeOffset.UtcNow;
            var cutoff = now.AddDays(-Math.Clamp(settings.NodeCheckRetentionDays, 1, 3650)).ToUnixTimeSeconds();
            var changed = new List<NodeCheckHistory>();
            var summaries = new Dictionary<string, NodeCheckSummary>();
            foreach (var row in history)
            {
                if (row.MissingSince != 0 && row.MissingSince <= cutoff)
                {
                    await db.DeleteAsync(row);
                    continue;
                }

                if (present.Contains(row.Key))
                {
                    if (row.MissingSince != 0)
                    {
                        row.MissingSince = 0;
                        changed.Add(row);
                    }
                    summaries[row.Key] = Summarize(row, settings.NodeCheckRecentCount);
                }
                else if (row.MissingSince == 0)
                {
                    row.MissingSince = now.ToUnixTimeSeconds();
                    changed.Add(row);
                }
            }

            if (changed.Count > 0)
            {
                await db.UpdateAllAsync(changed);
            }
            return keys.ToDictionary(pair => pair.Key,
                pair => (pair.Value, summaries.GetValueOrDefault(pair.Value)));
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(NodeCheckHistoryManager), ex);
            return [];
        }
        finally
        {
            Gate.Release();
        }
    }

    private static NodeCheckSummary Summarize(NodeCheckHistory history, int recentCount)
    {
        var delays = (JsonUtils.Deserialize<List<int>>(history.RecentDelays) ?? [])
            .TakeLast(Math.Clamp(recentCount, 1, MaxRecentChecks)).ToArray();
        var successful = delays.Where(delay => delay >= 0).Order().ToArray();
        double? median = successful.Length == 0 ? null
            : (successful[(successful.Length - 1) / 2] + (double)successful[successful.Length / 2]) / 2;
        return new(history.Attempts, (double)history.Successes / history.Attempts, delays.Length,
            delays.Length == 0 ? 0 : (double)successful.Length / delays.Length, median,
            history.LastSuccess == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(history.LastSuccess));
    }
}
