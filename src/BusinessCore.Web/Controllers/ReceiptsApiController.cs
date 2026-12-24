using BusinessCore.Application.Billing;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>
/// 入金の JSON API。外部のプログラム（入金消込のバッチ）が、請求先と自社の口座を読み、入金を登録するための入口。
/// 照会（GET）は、画面と同じ Cookie、または Bearer（API トークン）。登録（POST）は<b>Bearer だけ</b>で、偽造防止トークンは要らない（<see cref="BearerAwareAntiforgeryFilter"/>）。
/// 認証できなければ 401、権限がなければ 403 を返す（ログイン画面へはリダイレクトしない）。権限は「入金」の機能（照会・登録）で、トークンの権限で判定する。
/// </summary>
/// <param name="service">入金の登録。</param>
/// <param name="reference">参照用の一覧。</param>
/// <param name="unmatched">未消込の入金。</param>
[ApiController]
[Route("api")]
public sealed class ReceiptsApiController(ReceiptService service, ReceiptReferenceService reference, UnmatchedReceiptService unmatched) : ControllerBase
{
    /// <summary>
    /// 入金を登録できる請求先の一覧（請求先、名称カナ、振込名義、入金残）を返す。入金残は、入金残一覧の画面と同じ情報なので、請求の照会の権限も必要。
    /// </summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>請求先の一覧（コード順）。</returns>
    [HttpGet("billing-customers")]
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.View)]
    [RequirePermission(PermissionFeature.Invoices, PermissionLevel.View)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IReadOnlyList<BillingPartyItem>> BillingCustomers(CancellationToken ct) => await reference.BillingPartiesAsync(ct);

    /// <summary>入金の振込先に選べる、自社の銀行口座の一覧を返す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>口座の一覧（口座コード順）。</returns>
    [HttpGet("bank-accounts")]
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.View)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IReadOnlyList<BankAccountItem>> BankAccounts(CancellationToken ct) => await reference.BankAccountsAsync(ct);

    /// <summary>入金の明細に使える区分の一覧を返す。バッチが、振込・手数料の区分の Id を、扱いから引き当てるために読む。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>区分の一覧（コード順）。</returns>
    [HttpGet("receipt-categories")]
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.View)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IReadOnlyList<ReceiptCategoryItem>> ReceiptCategories(CancellationToken ct) => await reference.ReceiptCategoriesAsync(ct);

    /// <summary>
    /// 入金を登録する（画面と同じ検査と仕訳）。送信番号（<c>submissionToken</c>）は必須で、同じ番号の2回目は、新しく登録せず、登録済みの入金を 200 で返す。
    /// </summary>
    /// <param name="input">入金の内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>新しく登録したら 201、登録済みなら 200、入力の誤りは 400、競合・別の内容の同じ送信番号は 409。</returns>
    [HttpPost("receipts")]
    [Authorize(AuthenticationSchemes = ApiTokenAuthentication.Scheme)]
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Edit)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ReceiptRegistration>> Register(ReceiptInput input, CancellationToken ct)
    {
        if (input.SubmissionToken is null || input.SubmissionToken == Guid.Empty)
        {
            ModelState.AddModelError("submissionToken", "送信番号（submissionToken）は、空でない UUID で必ず付けてください。");
            return ValidationProblem(ModelState);
        }

        if (input.Lines.Any(l => l is null))
        {
            ModelState.AddModelError("lines", "明細に空の行があります。");
            return ValidationProblem(ModelState);
        }

        try
        {
            // 人が却下した預かりと同じ送信番号は、登録しない（却下を、あとから無効にしない）。
            await unmatched.EnsureNotRejectedAsync(input.SubmissionToken.Value, ct);
            var registered = await service.RegisterAsync(input, ct);
            // 同じ送信番号で、未消込として預けてあれば、登録した入金で確定にする（預けたあとに、バッチが登録できるようになった場合）。
            await unmatched.ResolveByTokenAsync(input.SubmissionToken.Value, registered.Id, ct);
            return registered.AlreadyRegistered ? Ok(registered) : StatusCode(StatusCodes.Status201Created, registered);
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
    /// <summary>
    /// 請求先を特定できなかった・金額が入金残と合わなかった入金を、未消込として預ける。人が画面で確定する。
    /// 送信番号（<c>submissionToken</c>）は必須で、同じ番号の2回目は、新しく預けず、預かり済みのものを 200 で返す。
    /// </summary>
    /// <param name="input">預ける入金の内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>新しく預けたら 201、預かり済みなら 200、入力の誤りは 400、別の内容の同じ送信番号・登録済みの送信番号は 409。</returns>
    [HttpPost("unmatched-receipts")]
    [Authorize(AuthenticationSchemes = ApiTokenAuthentication.Scheme)]
    [RequirePermission(PermissionFeature.Receipts, PermissionLevel.Edit)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<UnmatchedReceiptDeposit>> Deposit(UnmatchedReceiptDepositInput input, CancellationToken ct)
    {
        try
        {
            var deposit = await unmatched.DepositAsync(input, ct);
            return deposit.AlreadyDeposited || deposit.AlreadyRegistered ? Ok(deposit) : StatusCode(StatusCodes.Status201Created, deposit);
        }
        catch (DomainException ex)
        {
            return Problem(title: "未消込の入金を預けられません。", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (ConcurrencyException ex)
        {
            return Problem(title: "ほかの更新と重なりました。", detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }
}
