namespace Rawnaq.Web.Presentation;

// Resource keys describe columns. Each page owns its authorized row markup and actions.
public sealed record DashboardList(
    string Id, string Title, string[] Columns, string RowsPartial, object PageData, int Count,
    string EmptyMessage, string? Facet = null, string? DateLabel = null,
    string? ScopeNote = null, int[]? Sortable = null, bool RoleFilter = false, bool ServerPaged = false);
