using Rawnaq.Domain.Accounts;

namespace Rawnaq.Application.Accounts;

public enum MerchantPermission { View, Edit, Review, Export, ViewTeam, ViewBalance, Consume, Purchase, ManageFinancialGrants, Audit, ManageStores, EditStoreBrand, ViewCreditHistory }

public static class MerchantPermissions
{
    public static bool Allows(MerchantRole role, MerchantPermission permission, bool purchase, bool consume) =>
        Enum.IsDefined(role) && Enum.IsDefined(permission) && (role == MerchantRole.Owner || permission switch
        {
            MerchantPermission.View => true,
            MerchantPermission.ManageStores => role == MerchantRole.Manager,
            MerchantPermission.EditStoreBrand => role is MerchantRole.Manager or MerchantRole.Editor,
            MerchantPermission.Edit => role is MerchantRole.Manager or MerchantRole.Editor,
            MerchantPermission.Review => role is MerchantRole.Manager or MerchantRole.Reviewer,
            MerchantPermission.Export or MerchantPermission.ViewTeam or MerchantPermission.ViewBalance or MerchantPermission.ViewCreditHistory => role == MerchantRole.Manager,
            MerchantPermission.Consume => role == MerchantRole.Manager || role == MerchantRole.Editor && consume,
            MerchantPermission.Purchase => role == MerchantRole.Manager && purchase,
            _ => false
        });

    public static bool CanManage(MerchantRole actor, MerchantRole target) => target is
        MerchantRole.Editor or MerchantRole.Reviewer or MerchantRole.Viewer
        ? actor is MerchantRole.Owner or MerchantRole.Manager
        : target == MerchantRole.Manager && actor == MerchantRole.Owner;
}

public interface IMerchantTeam
{
    Task<IReadOnlyList<MerchantScope>> ScopesAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<ReceivedInvitation>> ReceivedInvitationsAsync(CancellationToken cancellationToken);
    Task<MerchantTeamResult> DeclineAsync(long invitationId, CancellationToken cancellationToken);
    Task<bool> AllowsAsync(long accountId, MerchantPermission permission, CancellationToken cancellationToken);
    Task<MerchantTeamView?> ReadAsync(long accountId, CancellationToken cancellationToken);
    Task<MerchantTeamResult> InviteAsync(long accountId, string email, MerchantRole role, Uri landing,
        string locale, CancellationToken cancellationToken);
    Task<MerchantTeamResult> ChangeInvitationAsync(long accountId, long invitationId, bool cancel, Uri? landing,
        string locale, CancellationToken cancellationToken);
    Task<MerchantTeamResult> ChangeMemberAsync(long accountId, long memberId, MerchantRole role, bool remove,
        bool purchase, bool consume, CancellationToken cancellationToken);
    Task<MerchantTeamResult> AcceptAsync(string token, MerchantInviteRegistration? registration, CancellationToken cancellationToken, long? expectedInvitationId = null);
}

public enum MerchantTeamResult { Success, Invalid, Forbidden, AlreadyMember, PendingInvitation, Cooldown }
public sealed record MerchantScope(long AccountId, MerchantRole Role, string Name = "", bool CanOpenTeam = false, int? MemberCount = null,
    long? AvailableCredits = null);
public sealed record ReceivedInvitation(long Id, string Workspace, MerchantRole Role);
public sealed record MerchantTeamMember(long UserId, string Name, MerchantRole Role, bool Purchase, bool Consume);
public sealed record MerchantTeamInvite(long Id, string Address, MerchantRole Role, DateTime ExpiresAtUtc);
public sealed record MerchantTeamEvent(long ActorId, long? TargetId, string Action, DateTime AtUtc);
public sealed record MerchantTeamView(MerchantRole Role, IReadOnlyList<MerchantTeamMember> Members,
    IReadOnlyList<MerchantTeamInvite> Invitations, IReadOnlyList<MerchantTeamEvent> Events);
public sealed record MerchantInviteRegistration(string Name, string Password, string Locale, string TermsVersion, string PrivacyVersion);
