using Rawnaq.Application.Accounts;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Presentation;

public sealed record AuditRow(DateTime AtUtc, string Actor, string Target, string Action, string Reason,
    string Before, string After, string Reference)
{
    public static AuditRow From(PlatformAudit entry, UiText text)
    {
        // Historical references remain meaningful after deletion. Never join a target ID to a user.
        var entity = text["Platform.EntityType." + entry.EntityType];
        var target = entry.TargetId > 0 ? $"{entity} #{entry.TargetId}" : $"{entity} · {text["Platform.NoTargetId"]}";
        var actor = entry.ActorId switch
        {
            null => text["Platform.System"],
            > 0 => $"{text["Platform.EntityType.User"]} #{entry.ActorId}",
            _ => text["Platform.UnknownActor"]
        };
        return new(entry.AtUtc, actor, target, text["Platform.Action." + entry.Action],
            text["Platform.Reason." + entry.Reason], Change(entry.Before, text), Change(entry.After, text),
            entry.Id > 0 ? $"#{entry.Id}" : "—");
    }

    private static string Change(string? value, UiText text)
    {
        if (string.IsNullOrEmpty(value)) return "—";
        if (PlatformAccess.Roles.Contains(value)) return text["Platform.Role." + value];
        if (value is "Active" or "Suspended") return text["Platform." + value];
        var parts = value.Split(':', 2);
        if (parts.Length == 2 && parts[1] is ("allow" or "deny") && PlatformAccess.Permissions.Any(p => p.Code == parts[0]))
            return text[parts[0]] + " · " + text["Platform.Action." + parts[1]];
        return text["Platform.HiddenValue"];
    }
}
