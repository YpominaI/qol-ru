namespace ServiceLib.Models.Dto;

[Serializable]
public partial class ProfileItemModel : ReactiveObject
{
    public bool IsActive { get; set; }
    public string IndexId { get; set; }
    public EConfigType ConfigType { get; set; }
    public string Remarks { get; set; }
    public string Address { get; set; }
    public int Port { get; set; }
    public string Network { get; set; }
    public string StreamSecurity { get; set; }
    public string Subid { get; set; }
    public string SubRemarks { get; set; }
    public string? SubscriptionColor { get; set; }
    public string? SubscriptionNameColor { get; set; }
    public string? SubscriptionGroupColor { get; set; }
    public int Sort { get; set; }
    public string? NodeCheckKey { get; set; }

    [Reactive]
    public partial NodeCheckSummary? NodeChecks { get; set; }

    public string NodeCheckDisplay => NodeChecks is { } stats ? $"{stats.Rate:0%}|{stats.Attempts}" : "";

    public string? NodeCheckDetails => NodeChecks is not { } stats ? null
        : $"Последние {stats.RecentCount}: {stats.RecentRate:P0}\n"
            + $"Медиана успешных из них: {(stats.MedianDelay is { } delay ? $"{delay:0.#} мс" : "—")}\n"
            + $"Последний успех: {stats.LastSuccess?.ToLocalTime().ToString("g") ?? "—"}";

    public void SetNodeChecks(NodeCheckSummary? stats)
    {
        NodeChecks = stats;
        this.RaisePropertyChanged(nameof(NodeCheckDisplay));
        this.RaisePropertyChanged(nameof(NodeCheckDetails));
    }

    [Reactive]
    public partial int Delay { get; set; }

    public decimal Speed { get; set; }

    [Reactive]
    public partial string DelayVal { get; set; }

    [Reactive]
    public partial string SpeedVal { get; set; }

    [Reactive]
    public partial string IpInfo { get; set; }

    [Reactive]
    public partial string TodayUp { get; set; }

    [Reactive]
    public partial string TodayDown { get; set; }

    [Reactive]
    public partial string TotalUp { get; set; }

    [Reactive]
    public partial string TotalDown { get; set; }

    public string GetSummary()
    {
        var summary = $"[{ConfigType}] {Remarks}";
        if (!ConfigType.IsComplexType())
        {
            summary += $"({Address}:{Port})";
        }

        return summary;
    }
}
