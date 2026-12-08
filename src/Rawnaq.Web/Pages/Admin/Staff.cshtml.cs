using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Pages.Admin;

[EnableRateLimiting(PlatformAccess.AttemptPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class StaffModel(IPlatformStaffAccess access) : PageModel
{
    [BindProperty(SupportsGet = true)] public long After { get; set; }
    [BindProperty] public StaffChangeInput Input { get; set; } = new();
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
        ModelState.Clear();
        return await CompleteAsync(await access.ReauthenticateAsync(password ?? "", code ?? "", cancellationToken), cancellationToken);
    }

    public async Task<IActionResult> OnPostChangeAsync(CancellationToken cancellationToken)
    {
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
