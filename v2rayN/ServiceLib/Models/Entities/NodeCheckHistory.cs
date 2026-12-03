namespace ServiceLib.Models.Entities;

public class NodeCheckHistory
{
    [PrimaryKey]
    public string Key { get; set; }
    public long Attempts { get; set; }
    public long Successes { get; set; }
    public long LastSuccess { get; set; }
    public long MissingSince { get; set; }
    public string RecentDelays { get; set; } = "[]";
}
