using Rawnaq.Application.Accounts;
using Rawnaq.Web.Accounts;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Pages.Admin;

public sealed class LoginModel(IAccountAccess access, RegistrationSite registration, UiText text)
    : LoginPageModel(LoginPortal.Staff, access, registration, text);
