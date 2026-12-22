using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;
using Rawnaq.Web.Accounts;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Pages.Admin;

[EnableRateLimiting(PlatformAccess.AttemptPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class StaffModel(IPlatformStaffAccess access, UiText text) : PageModel
{
    [BindProperty(SupportsGet = true)] public long After { get; set; }
    public StaffChangeInput Input { get; private set; } = new();
    [TempData] public string? StaffNotice { get; set; }
    public IReadOnlyList<PlatformStaff> Staff { get; private set; } = [];
    public bool Verified { get; private set; }
    public string? EnrollmentCode { get; private set; }

    public async Task<IActionResult> OnPostAuthenticatorAsync(long targetId, CancellationToken cancellationToken)
    {
        EnrollmentCode = await access.IssueAuthenticatorEnrollmentAsync(targetId, cancellationToken);
        if (EnrollmentCode is null)
            return Forbid();
        await LoadAsync(cancellationToken);
        return Page();
    }

    public Task OnGetAsync(CancellationToken cancellationToken) => LoadAsync(cancellationToken);

    public async Task<IActionResult> OnPostVerifyAsync(string? password, string? code, CancellationToken cancellationToken)
    {
        ModelState.CheckProof("verify", password, code, true, text);
        if (!ModelState.IsValid) { await LoadAsync(cancellationToken); return Page(); }
        return await CompleteAsync(await access.ReauthenticateAsync(password ?? "", code ?? "", cancellationToken), cancellationToken);
    }

    public async Task<IActionResult> OnPostChangeAsync([Bind(Prefix = "Input")] StaffChangeInput input, CancellationToken cancellationToken)
    {
        Input = input;
        if (input.Action is "assign" or "remove" && !PlatformAccess.Roles.Contains(input.Value ?? ""))
            ModelState.Issue("Input.Value", "Validation.SelectRole", text);
        if (input.Action is "allow" or "deny" or "clear" && !PlatformAccess.Permissions.Any(p => p.Code == input.Value))
            ModelState.Issue("Input.Value", "Validation.SelectPermission", text);
        if (input.Reason is not ("RoleChange" or "AccessReview" or "Security"))
            ModelState.Issue("Input.Reason", "Validation.SelectReason", text);

        var result = ModelState.IsValid
            ? await access.ChangeAsync(new PlatformStaffChange(Input.TargetId, Input.Action, Input.Value, Input.Reason), cancellationToken)
            : PlatformAccessResult.Invalid;
        return await CompleteAsync(result, cancellationToken);
    }

    private async Task<IActionResult> CompleteAsync(PlatformAccessResult result, CancellationToken cancellationToken)
    {
        if (result == PlatformAccessResult.Forbidden)
            return Forbid();
        if (result == PlatformAccessResult.Success)
        {
            StaffNotice = "Platform.Success";
            return RedirectToPage(new { After, culture = CultureInfo.CurrentUICulture.Name });
        }
        StaffNotice = $"Platform.Result.{result}";
        Response.StatusCode = StatusCodes.Status400BadRequest;
        await LoadAsync(cancellationToken);
        return Page();
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        Verified = await access.IsRecentlyVerifiedAsync(cancellationToken);
        Staff = await access.ListStaffAsync(Math.Max(After, 0), cancellationToken);
    }

    public sealed class StaffChangeInput
    {
        [Range(1, long.MaxValue, ErrorMessage = "Platform.Result.Invalid")]
        public long TargetId { get; set; }
        [Required(ErrorMessage = "Platform.Result.Invalid"), StringLength(20, ErrorMessage = "Platform.Result.Invalid")]
        public string Action { get; set; } = "";
        [StringLength(100, ErrorMessage = "Platform.Result.Invalid")]
        public string? Value { get; set; }
        [Required(ErrorMessage = "Platform.Result.Invalid"), StringLength(20, ErrorMessage = "Platform.Result.Invalid")]
        public string Reason { get; set; } = "";
    }
}
