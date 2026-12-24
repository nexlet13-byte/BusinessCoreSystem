using BusinessCore.Application.Billing;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>入金の登録 API の結果。</summary>
/// <param name="Id">入金の Id。</param>
/// <param name="ReceiptNumber">入金番号。</param>
/// <param name="AlreadyRegistered">同じ送信番号で、すでに登録されていたか（そのときは、新しい入金は作られていない）。</param>
public sealed record ReceiptApiResult(int Id, string ReceiptNumber, bool AlreadyRegistered);

/// <summary>
/// 入金の JSON API。外部のプログラム（入金消込のバッチ）が、請求先と自社の口座を読み、入金を登録するための入口。
/// 照会（GET）は、画面と同じ Cookie、または Bearer（API トークン）。登録（POST）は<b>Bearer だけ</b>で、偽造防止トークンは要らない（<see cref="BearerAwareAntiforgeryFilter"/>）。
/// 認証できなければ 401、権限がなければ 403 を返す（ログイン画面へはリダイレクトしない）。権限は「入金」の機能（照会・登録）で、トークンの権限で判定する。
/// </summary>
/// <param name="service">入金の登録。</param>
/// <param name="reference">参照用の一覧。</param>
[ApiController]
[Route("api")]
public sealed class ReceiptsApiController(ReceiptService service, ReceiptReferenceService reference) : ControllerBase
{
    /// <summary>入金を登録できる請求先の一覧（請求先、名称カナ、振込名義、入金残）を返す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>請求先の一覧（コード順）。</returns>
    [HttpGet("billing-customers")]
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.View)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IReadOnlyList<BillingPartyItem>> BillingCustomers(CancellationToken ct) => await reference.BillingPartiesAsync(ct);

    /// <summary>入金の振込先に選べる、自社の銀行口座の一覧を返す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>口座の一覧（口座コード順）。</returns>
    [HttpGet("bank-accounts")]
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.View)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IReadOnlyList<BankAccountItem>> BankAccounts(CancellationToken ct) => await reference.BankAccountsAsync(ct);

    /// <summary>
    /// 入金を登録する（画面と同じ検査と仕訳）。送信番号（<c>submissionToken</c>）は必須で、同じ番号の2回目は、新しく登録せず、登録済みの入金を 200 で返す。
    /// </summary>
    /// <param name="input">入金の内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>新しく登録したら 201、登録済みなら 200、入力の誤りは 400、競合は 409。</returns>
    [HttpPost("receipts")]
    [Authorize(AuthenticationSchemes = ApiTokenAuthentication.Scheme)]
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Edit)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ReceiptApiResult>> Register(ReceiptInput input, CancellationToken ct)
    {
        if (input.SubmissionToken is null)
        {
            ModelState.AddModelError(nameof(ReceiptInput.SubmissionToken), "送信番号（submissionToken）は必須です。");
            return ValidationProblem(ModelState);
        }

        try
        {
            var registered = await service.RegisterAsync(input, ct);
            var result = new ReceiptApiResult(registered.Id, registered.ReceiptNumber, registered.AlreadyRegistered);
            return registered.AlreadyRegistered ? Ok(result) : StatusCode(StatusCodes.Status201Created, result);
        }
        catch (DomainException ex)
        {
            return Problem(title: "入金を登録できません。", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (ConcurrencyException ex)
        {
            return Problem(title: "ほかの更新と重なりました。", detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }
}
