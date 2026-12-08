using Rawnaq.Application.Accounts;
using Rawnaq.Web.Accounts;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Pages.Account;

public sealed class LoginModel(IAccountAccess access, RegistrationSite registration, UiText text)
    : LoginPageModel(LoginPortal.Merchant, access, registration, text);
