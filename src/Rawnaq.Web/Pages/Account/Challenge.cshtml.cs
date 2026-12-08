using Rawnaq.Application.Accounts;
using Rawnaq.Web.Accounts;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Pages.Account;

public sealed class ChallengeModel(IAccountAccess access, UiText text)
    : ChallengePageModel(LoginPortal.Merchant, access, text);
