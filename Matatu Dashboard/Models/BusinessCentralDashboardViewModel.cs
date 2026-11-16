namespace Matatu_Dashboard.Models;

public class BusinessCentralDashboardViewModel
{
    public DateTime RetrievedAt { get; set; }
    public string? ErrorMessage { get; set; }
    public string SelectedRange { get; set; } = "today";
    public List<DashboardSectionViewModel> Sections { get; set; } = [];

    /// <summary>
    /// Loading performance for the same range, shown as a widget on the dashboard so the queueing
    /// picture is visible without leaving the page.
    /// </summary>
    public LoadingTripsViewModel? Loading { get; set; }

    /// <summary>
    /// Rolling seven-day flow by transaction type for the strip at the top of the board. It is
    /// deliberately independent of <see cref="SelectedRange"/> so the same window is always
    /// comparable, and it carries the previous seven days so each stream can show movement.
    /// </summary>
    public TypeFlowViewModel? Flow { get; set; }
}

public class TypeFlowViewModel
{
    public DashboardChartViewModel? Chart { get; set; }
    public List<TypeFlowStreamViewModel> Streams { get; set; } = [];
    public DateTime WindowStart { get; set; }
    public DateTime WindowEnd { get; set; }
    public decimal CurrentTotal => Streams.Sum(stream => stream.CurrentAmount);
    public decimal PreviousTotal => Streams.Sum(stream => stream.PreviousAmount);
}

public class TypeFlowStreamViewModel
{
    public string Name { get; set; } = string.Empty;
    public decimal CurrentAmount { get; set; }
    public decimal PreviousAmount { get; set; }

    /// <summary>Movement against the previous seven days; null when there is no baseline yet.</summary>
    public decimal? ChangePercent => PreviousAmount <= 0
        ? null
        : (CurrentAmount - PreviousAmount) / PreviousAmount * 100m;
}

public class DashboardSectionViewModel
{
    public string Title { get; set; } = string.Empty;
    public string ServiceUrl { get; set; } = string.Empty;
    public string? FilterDescription { get; set; }
    public int TotalRecords { get; set; }
    public string? ErrorMessage { get; set; }
    public TransactionManagementViewModel? Management { get; set; }
    public List<DashboardMetricViewModel> Metrics { get; set; } = [];
    public List<DashboardChartViewModel> Charts { get; set; } = [];
    public List<DashboardHighlightViewModel> Highlights { get; set; } = [];
    public List<string> Columns { get; set; } = [];
    public List<Dictionary<string, string>> Rows { get; set; } = [];
}

public class DashboardMetricViewModel
{
    public string Label { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string? Note { get; set; }
}

public class DashboardChartViewModel
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Type { get; set; } = "doughnut";
    public List<string> Labels { get; set; } = [];
    public List<int> Values { get; set; } = [];

    /// <summary>
    /// Multi-series payload for charts that plot one line/area per category (for example the
    /// transaction flow by type, where each type is its own stream). Single-series charts leave
    /// this empty and keep using <see cref="Values"/>.
    /// </summary>
    public List<ChartSeriesViewModel> Series { get; set; } = [];

    /// <summary>
    /// Optional comparison line drawn on its own axis — the distinct-vehicle count per bucket sits
    /// alongside the money bands without sharing their scale.
    /// </summary>
    public string? OverlayName { get; set; }
    public List<int> OverlayValues { get; set; } = [];
}

public class ChartSeriesViewModel
{
    public string Name { get; set; } = string.Empty;
    public List<int> Values { get; set; } = [];
}

public class DashboardHighlightViewModel
{
    public string Label { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

public class TransactionManagementViewModel
{
    public List<DashboardMetricViewModel> Overview { get; set; } = [];
    public DashboardChartViewModel? CollectionsTrendChart { get; set; }
    public DashboardChartViewModel? TopMatatusChart { get; set; }
    public DashboardChartViewModel? AgentPerformanceChart { get; set; }
    public DashboardChartViewModel? TypeMixChart { get; set; }
    public List<ManagementRankingItemViewModel> TopMatatus { get; set; } = [];
    public List<ManagementRankingItemViewModel> BottomMatatus { get; set; } = [];
    public List<AgentPerformanceItemViewModel> AgentPerformance { get; set; } = [];
    public List<ManagementExceptionViewModel> Exceptions { get; set; } = [];
    public List<Dictionary<string, string>> RecentTransactions { get; set; } = [];
}

public class ManagementRankingItemViewModel
{
    public string Label { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
}

public class AgentPerformanceItemViewModel
{
    public string Agent { get; set; } = string.Empty;
    public string TotalAmount { get; set; } = string.Empty;
    public string TransactionCount { get; set; } = string.Empty;
    public string AverageTicket { get; set; } = string.Empty;
}

public class ManagementExceptionViewModel
{
    public string Severity { get; set; } = "low";
    public string Title { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
}
