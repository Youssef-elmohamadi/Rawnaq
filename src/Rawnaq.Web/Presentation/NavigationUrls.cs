using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;

namespace Rawnaq.Web.Presentation;

internal static class NavigationUrls
{
    private static readonly HashSet<string> PageState = new(StringComparer.OrdinalIgnoreCase)
    {
        "after", "catalog", "create", "createdFrom", "createdThrough", "document", "edit", "filter",
        "from", "id", "image", "job", "kind", "number", "oldest", "p", "panel", "platform", "preview",
        "productId", "projectId", "purchase", "quote", "search", "section", "service", "sheet", "shell",
        "sort", "staff", "status", "storeId", "storeSearch", "tab", "through", "view", "worker", "workspace"
    };

    // Do this before authentication constructs a challenge URL or MVC generates a form action.
    public static void RemoveProofs(HttpRequest request)
    {
        if (!request.QueryString.HasValue) return;
        var path = PagePath(request.Path);
        var filtered = new Dictionary<string, StringValues>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in request.Query)
        {
            var key = name.ToLowerInvariant();
            if (key == "returnurl")
            {
                if (IsSignIn(path) && values.Count == 1 && Local(request, values[0], false) is { } target)
                    filtered[name] = target;
                continue;
            }
            if (key == "flow")
            {
                if (ValidFlow(path, values)) filtered[name] = values;
                else if (IsProofPage(path)) filtered[name] = "invalid";
                continue;
            }
            if (key is "culture" or "ui-culture")
            {
                if (values.Count == 1 && values[0] is "ar" or "en") filtered[name] = values;
                continue;
            }
            if (IsProofPage(path) || IsSignIn(path))
            {
                // The sign-in forms also post to the current URL. Never echo arbitrary query fields there.
                if (key == "handler" && HttpMethods.IsPost(request.Method) && values.Count == 1 &&
                    values[0]?.ToLowerInvariant() is "stage" or "accept" or "confirm" or "recover")
                    filtered[name] = values;
                continue;
            }
            if (key.Contains("token") || key.Contains("password") || key.Contains("secret") ||
                key.Contains("proof") || key.EndsWith("code", StringComparison.Ordinal) ||
                key is "invitation" or "invitationlink" or "confirmation" or "recovery" or "userid"
                    or "ticket" or "key" or "returnto" or "redirect" or "redirect_uri" or "next")
                continue;
            filtered[name] = values;
        }
        if (filtered.Count != request.Query.Count || filtered.Any(pair => pair.Value != request.Query[pair.Key]))
            request.QueryString = QueryString.Create(filtered);
    }

    public static string Current(HttpRequest request, string? culture = null) =>
        request.PathBase.Add(request.Path).ToUriComponent() +
        State(request, PagePath(request.Path), request.Query, culture, true);

    public static string? Local(HttpRequest request, string? target, bool allowSignIn = true)
    {
        if (target is not { Length: > 0 and <= 2048 } || target.Any(char.IsControl)) return null;
        var parts = target.Split('#', 2)[0].Split('?', 2);
        var path = parts[0];
        if (path.StartsWith("~/", StringComparison.Ordinal)) path = request.PathBase + path[1..];
        if (!path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal) ||
            path.Contains('\\') || path.Contains('%') || path.Split('/').Any(segment => segment is "." or "..") ||
            !new PathString(path).StartsWithSegments(request.PathBase, out var relative)) return null;

        var query = QueryHelpers.ParseQuery(parts.Length == 2 ? parts[1] : "");
        if (query.ContainsKey("handler")) return null;
        return path + State(request, PagePath(relative), query, null, allowSignIn);
    }

    private static QueryString State(HttpRequest request, string path, IEnumerable<KeyValuePair<string, StringValues>> query,
        string? culture, bool allowSignIn)
    {
        var state = new Dictionary<string, StringValues>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in query)
        {
            if (values.Count != 1 || values[0] is not { } value) continue;
            switch (name.ToLowerInvariant())
            {
                case "culture" or "ui-culture":
                    if (culture is null && value is "ar" or "en") state[name] = value;
                    break;
                case "flow":
                    if (ValidFlow(path, values)) state[name] = value;
                    break;
                case "returnurl":
                    if (allowSignIn && IsSignIn(path) && Local(request, value, false) is { } target)
                        state[name] = target;
                    break;
                default:
                    if (!IsProofPage(path) && !IsSignIn(path) && PageState.Contains(name)) state[name] = value;
                    break;
            }
        }
        if (culture is not null) state["culture"] = culture;
        return QueryString.Create(state);
    }

    private static string PagePath(PathString path) => path.Value?.TrimEnd('/').ToLowerInvariant() ?? "";
    private static bool IsSignIn(string path) => path is "/account/login" or "/account/challenge"
        or "/admin/login" or "/admin/challenge" or "/account/home" or "/account/register";
    private static bool IsProofPage(string path) => path is "/account/confirm" or "/account/confirmemailchange"
        or "/account/acceptteaminvitation" or "/account/password/reset";

    private static bool ValidFlow(string path, StringValues values) =>
        values.Count == 1 && IsProofPage(path) &&
        values[0] is { } value && value.Length == (path is "/account/confirm" or "/account/password/reset" ? 36 : 32) &&
        Guid.TryParseExact(value, value.Length == 36 ? "D" : "N", out _);
}
