using Rawnaq.Application.Accounts;
using Rawnaq.Web.Accounts;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Pages.Admin;

public sealed class ChallengeModel(IAccountAccess access, UiText text)
    : ChallengePageModel(LoginPortal.Staff, access, text);
