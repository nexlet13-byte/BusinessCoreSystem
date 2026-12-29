using BusinessCore.Application.Accounting;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Permissions;
using BusinessCore.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BusinessCore.Web.Controllers;

/// <summary>
/// 給与・預り金の仕訳の JSON API。勤怠システムが、給与の支給・会社負担・預り金の納付の仕訳を基幹に登録し、取り消し、状態を確かめるための入口。
/// <b>Bearer（API トークン）だけ</b>で、画面の Cookie では入れない。偽造防止トークンは要らない（<see cref="BearerAwareAntiforgeryFilter"/>）。
/// 認証できなければ 401、権限がなければ 403 を返す。権限は「給与仕訳」の機能（照会・登録・取消）で、トークンの権限で判定する。
/// </summary>
/// <param name="service">給与の仕訳の登録・取消・照会。</param>
[ApiController]
[Route("api")]
public sealed class PayrollJournalsApiController(PayrollJournalService service) : ControllerBase
{
    /// <summary>
    /// 給与の支給（と会社負担）の仕訳を登録する。送信番号（<c>submissionToken</c>）は必須で、同じ番号・同じ内容の2回目は、新しく登録せず 200 で返す。
    /// </summary>
    /// <param name="input">給与の合計額。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>新しく登録したら 201、登録済みなら 200、入力の誤りは 400、同じ送信番号で内容が違う・取り消し済み・同じ月が登録済みは 409。</returns>
    [HttpPost("payroll-journals")]
    [Authorize(AuthenticationSchemes = ApiTokenAuthentication.Scheme)]
    [RequirePermission(PermissionFeature.PayrollJournals, PermissionLevel.Edit)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<ActionResult<PayrollPostingResult>> RegisterPayroll(PayrollJournalInput input, CancellationToken ct)
        => RunAsync("給与の仕訳を登録できません。", () => service.RegisterPayrollAsync(input, ct), r => r.AlreadyRegistered ? Ok(r) : StatusCode(StatusCodes.Status201Created, r));

    /// <summary>
    /// 預り金などの納付の仕訳を登録する。送信番号は必須で、同じ番号・同じ内容の2回目は、新しく登録せず 200 で返す。
    /// </summary>
    /// <param name="input">納付の内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>新しく登録したら 201、登録済みなら 200、入力の誤りは 400、同じ送信番号で内容が違う・取り消し済みは 409。</returns>
    [HttpPost("payroll-payments")]
    [Authorize(AuthenticationSchemes = ApiTokenAuthentication.Scheme)]
    [RequirePermission(PermissionFeature.PayrollJournals, PermissionLevel.Edit)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<ActionResult<PayrollPostingResult>> RegisterPayment(PayrollPaymentInput input, CancellationToken ct)
        => RunAsync("預り金の納付を登録できません。", () => service.RegisterPaymentAsync(input, ct), r => r.AlreadyRegistered ? Ok(r) : StatusCode(StatusCodes.Status201Created, r));

    /// <summary>給与の送信を取り消す（赤仕訳を作る）。すでに取り消し済みなら、新しく作らず 200 で返す。</summary>
    /// <param name="submissionToken">取り消す送信の送信番号。</param>
    /// <param name="date">赤仕訳の日付（省略すると、元の仕訳と同じ日付）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>取り消したら 200、取り消し済みも 200（<c>alreadyCancelled</c>。同時の取消の後から来た分も）、日付が範囲外・元の日付より前・空は 400、ないときは 404。</returns>
    [HttpDelete("payroll-journals/{submissionToken:guid}")]
    [Authorize(AuthenticationSchemes = ApiTokenAuthentication.Scheme)]
    [RequirePermission(PermissionFeature.PayrollJournals, PermissionLevel.Cancel)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<ActionResult<PayrollCancelResult>> CancelPayroll(Guid submissionToken, [FromQuery] DateOnly? date, CancellationToken ct)
        => EmptyDate() ?? RunAsync("給与の仕訳を取り消せません。", () => service.CancelAsync(submissionToken, PayrollPostingKind.Payroll, date, ct), Ok);

    /// <summary>納付の送信を取り消す（赤仕訳を作る）。すでに取り消し済みなら、新しく作らず 200 で返す。</summary>
    /// <param name="submissionToken">取り消す送信の送信番号。</param>
    /// <param name="date">赤仕訳の日付（省略すると、元の仕訳と同じ日付）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>取り消したら 200、取り消し済みも 200（<c>alreadyCancelled</c>。同時の取消の後から来た分も）、日付が範囲外・元の日付より前・空は 400、ないときは 404。</returns>
    [HttpDelete("payroll-payments/{submissionToken:guid}")]
    [Authorize(AuthenticationSchemes = ApiTokenAuthentication.Scheme)]
    [RequirePermission(PermissionFeature.PayrollJournals, PermissionLevel.Cancel)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<ActionResult<PayrollCancelResult>> CancelPayment(Guid submissionToken, [FromQuery] DateOnly? date, CancellationToken ct)
        => EmptyDate() ?? RunAsync("預り金の納付を取り消せません。", () => service.CancelAsync(submissionToken, PayrollPostingKind.Payment, date, ct), Ok);

    /// <summary>給与の送信の登録の状態を返す（勤怠システムが、送信済みかの突き合わせに使う）。</summary>
    /// <param name="submissionToken">送信番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>状態。ないときは 404。</returns>
    [HttpGet("payroll-journals/{submissionToken:guid}")]
    [Authorize(AuthenticationSchemes = ApiTokenAuthentication.Scheme)]
    [RequirePermission(PermissionFeature.PayrollJournals, PermissionLevel.View)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<ActionResult<PayrollPostingStatusView>> GetPayroll(Guid submissionToken, CancellationToken ct)
        => RunAsync("登録の状態を取得できません。", () => service.GetAsync(submissionToken, PayrollPostingKind.Payroll, ct), Ok);

    /// <summary>納付の送信の登録の状態を返す。</summary>
    /// <param name="submissionToken">送信番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>状態。ないときは 404。</returns>
    [HttpGet("payroll-payments/{submissionToken:guid}")]
    [Authorize(AuthenticationSchemes = ApiTokenAuthentication.Scheme)]
    [RequirePermission(PermissionFeature.PayrollJournals, PermissionLevel.View)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<ActionResult<PayrollPostingStatusView>> GetPayment(Guid submissionToken, CancellationToken ct)
        => RunAsync("登録の状態を取得できません。", () => service.GetAsync(submissionToken, PayrollPostingKind.Payment, ct), Ok);

    /// <summary>
    /// <c>?date=</c> のように、日付の指定が空のとき、元の日付で取り消さず 400 にする（指定したつもりの日付が、黙って無視されないように）。
    /// </summary>
    /// <returns>空の指定なら 400 の応答。そうでなければ null。</returns>
    private Task<ActionResult<PayrollCancelResult>>? EmptyDate()
        => Request.Query.TryGetValue("date", out var value) && string.IsNullOrWhiteSpace(value.ToString())
            ? Task.FromResult<ActionResult<PayrollCancelResult>>(Problem(title: "取消の日付が正しくありません。", detail: "取消の日付（date）は、yyyy-MM-dd の形で指定するか、指定しないでください。", statusCode: StatusCodes.Status400BadRequest))
            : null;

    /// <summary>処理を実行し、業務上の誤りを、400・404・409・503 の ProblemDetails にする。</summary>
    /// <typeparam name="T">処理の結果の型。</typeparam>
    /// <param name="title">誤りのときのタイトル。</param>
    /// <param name="work">処理。</param>
    /// <param name="ok">成功したときの応答の作り方。</param>
    /// <returns>応答。</returns>
    private async Task<ActionResult<T>> RunAsync<T>(string title, Func<Task<T>> work, Func<T, ActionResult> ok)
    {
        try
        {
            return ok(await work());
        }
        catch (RetryLaterException ex)
        {
            // 残高や在庫の再計算中など。入力の誤りではないので、400 でなく 503 にして、同じ内容でやり直せると伝える。
            Response.Headers.RetryAfter = "30";
            return Problem(title: "いまは保存できません。", detail: ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (DomainException ex)
        {
            return Problem(title: title, detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (NotFoundException)
        {
            return Problem(title: "対象が見つかりません。", detail: "この送信番号の登録はありません。", statusCode: StatusCodes.Status404NotFound);
        }
        catch (ConcurrencyException ex)
        {
            return Problem(title: "登録の状態と合いません。", detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }
}
