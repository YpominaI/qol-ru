namespace ServiceLib.Models.Dto;

public record NodeCheckSummary(long Attempts, double Rate, int RecentCount, double RecentRate,
    double? MedianDelay, DateTimeOffset? LastSuccess);
