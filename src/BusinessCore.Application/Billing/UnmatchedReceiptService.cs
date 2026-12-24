using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>未消込の入金を預けるときの入力（入金消込のバッチが、API で送る）。</summary>
public sealed class UnmatchedReceiptDepositInput
{
    /// <summary>送信番号（入金明細1行ごとの固定の番号）。同じ番号は1件しか預けられない。</summary>
    public Guid? SubmissionToken { get; set; }

    /// <summary>取込元の識別（銀行・口座・ファイルなど）。</summary>
    [Display(Name = "取込元")]
    [Required(ErrorMessage = "{0}を指定してください。")]
    [StringLength(UnmatchedReceipt.SourceMaxLength, ErrorMessage = "{0}は{1}文字以内で指定してください。")]
    public string Source { get; set; } = string.Empty;

    /// <summary>取込元のファイルの行番号。</summary>
    [Display(Name = "行番号")]
    [Range(0, int.MaxValue, ErrorMessage = "{0}が正しくありません。")]
    public int LineNo { get; set; }

    /// <summary>入金日。</summary>
    [Display(Name = "入金日")]
    [Required(ErrorMessage = "{0}を指定してください。")]
    public DateOnly? ReceiptDate { get; set; }

    /// <summary>入金額（円。0より大きい）。</summary>
    [Display(Name = "入金額")]
    [Required(ErrorMessage = "{0}を指定してください。")]
    [Range(typeof(decimal), "1", "999999999999", ErrorMessage = "{0}は{1}〜{2}で指定してください。")]
    public decimal? Amount { get; set; }

    /// <summary>振込人名（銀行の明細のとおり）。</summary>
    [Display(Name = "振込人名")]
    [Required(ErrorMessage = "{0}を指定してください。")]
    [StringLength(UnmatchedReceipt.PayerNameMaxLength, ErrorMessage = "{0}は{1}文字以内で指定してください。")]
    public string PayerName { get; set; } = string.Empty;

    /// <summary>正規化した振込人名（バッチが、名称カナと比べるためにそろえた形）。</summary>
    [Display(Name = "正規化した振込人名")]
    [Required(ErrorMessage = "{0}を指定してください。")]
    [StringLength(UnmatchedReceipt.PayerNameMaxLength, ErrorMessage = "{0}は{1}文字以内で指定してください。")]
    public string NormalizedName { get; set; } = string.Empty;

    /// <summary>候補の請求先（得意先の Id。特定できなければ null）。</summary>
    public int? CandidateCustomerId { get; set; }

    /// <summary>入金先の自社の銀行口座（口座の Id。分からなければ null）。</summary>
    public int? BankAccountId { get; set; }

    /// <summary>預けた理由。</summary>
    [Display(Name = "理由")]
    [StringLength(UnmatchedReceipt.ReasonMaxLength, ErrorMessage = "{0}は{1}文字以内で指定してください。")]
    public string? Reason { get; set; }
}

/// <summary>預けた結果。</summary>
/// <param name="Id">未消込の入金の Id（入金としてすでに登録済みで、預けなかったときは null）。</param>
/// <param name="AlreadyDeposited">同じ送信番号で、すでに預けてあったか（そのときは、新しく預けていない）。</param>
/// <param name="AlreadyRegistered">同じ送信番号の入金が、すでに入金として登録されていたか（バッチの流し直しなど。そのときは、預けていない）。</param>
/// <param name="ReceiptNumber">登録済みの入金の番号（<paramref name="AlreadyRegistered"/> のとき）。</param>
public sealed record UnmatchedReceiptDeposit(int? Id, bool AlreadyDeposited, bool AlreadyRegistered = false, string? ReceiptNumber = null);

/// <summary>未消込の入金の一覧の1行。</summary>
/// <param name="Id">主キー。</param>
/// <param name="ReceiptDate">入金日。</param>
/// <param name="Amount">入金額。</param>
/// <param name="PayerName">振込人名。</param>
/// <param name="Source">取込元。</param>
/// <param name="CandidateCode">候補の請求先のコード（なければ null）。</param>
/// <param name="CandidateName">候補の請求先の名称（なければ null）。</param>
/// <param name="Reason">預けた理由。</param>
/// <param name="Status">状態。</param>
/// <param name="ReceiptId">確定して登録した入金の Id。</param>
/// <param name="ReceiptNumber">確定して登録した入金の番号。</param>
/// <param name="Note">却下の理由。</param>
public sealed record UnmatchedReceiptListItem(
    int Id, DateOnly ReceiptDate, decimal Amount, string PayerName, string Source, string? CandidateCode, string? CandidateName,
    string Reason, UnmatchedReceiptStatus Status, int? ReceiptId, string? ReceiptNumber, string? Note);

/// <summary>振込名義の一覧の1行。</summary>
/// <param name="Id">主キー。</param>
/// <param name="PayerName">振込人名（銀行の明細のとおり）。</param>
/// <param name="NormalizedName">正規化した振込人名。</param>
/// <param name="CustomerCode">請求先のコード。</param>
/// <param name="CustomerName">請求先の名称。</param>
public sealed record PayerAliasListItem(int Id, string PayerName, string NormalizedName, string CustomerCode, string CustomerName);

/// <summary>
/// 未消込の入金の預かりと、人による確定・却下。預かりは入金消込のバッチ（API）から、確定・却下は画面から行う。
/// 確定は、画面の入金の登録（<see cref="ReceiptService"/>）で入金を登録したあとに、このサービスで「確定」にする。
/// 入金の送信番号に、預かった送信番号をそのまま使うので、確定の途中で止まって再送しても、入金は二重に登録されない。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="submissions">二重登録の防止（入金の送信番号の確認）。</param>
/// <param name="currentUser">操作しているユーザー（確定・却下の記録）。</param>
/// <param name="timeProvider">現在時刻を決める時計。</param>
public sealed class UnmatchedReceiptService(IAppDbContext db, SubmissionGuard submissions, ICurrentUser currentUser, TimeProvider timeProvider)
{
    /// <summary>送信番号の一意索引名。</summary>
    private const string TokenIndexName = "IX_UnmatchedReceipts_SubmissionToken";

    /// <summary>振込名義の正規化した名前の一意索引名。</summary>
    private const string AliasIndexName = "IX_CustomerPayerAliases_NormalizedName";

    /// <summary>未消込の入金を預ける（API）。同じ送信番号の2回目は、新しく預けず、預かり済みのものを返す。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>預けた結果。</returns>
    /// <exception cref="DomainException">入力が正しくないとき（請求先・口座がない、金額が0以下など）。</exception>
    /// <exception cref="ConcurrencyException">同じ送信番号で別の内容がすでに預けてあるとき、または、その送信番号で、別の内容（入金日が違う）の入金がすでに登録されているとき。</exception>
    public async Task<UnmatchedReceiptDeposit> DepositAsync(UnmatchedReceiptDepositInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var token = input.SubmissionToken is { } t && t != Guid.Empty ? t : throw new DomainException("送信番号は、空でない UUID で必ず付けてください。");
        var date = input.ReceiptDate ?? throw new DomainException("入金日を指定してください。");
        var amount = input.Amount is > 0 ? input.Amount.Value : throw new DomainException("入金額は、0より大きい金額で指定してください。");
        if (decimal.Truncate(amount) != amount)
        {
            throw new DomainException("入金額は、円の単位（整数）で指定してください。");
        }

        var today = timeProvider.Today();
        if (date < new DateOnly(2000, 1, 1) || date > today.AddYears(1))
        {
            throw new DomainException("入金日が正しくありません。");
        }

        var payerName = input.PayerName.Trim();
        var normalizedName = input.NormalizedName.Trim();
        if (payerName.Length == 0 || normalizedName.Length == 0)
        {
            throw new DomainException("振込人名と、正規化した振込人名を指定してください。");
        }

        if (await FindByTokenAsync(token, ct) is { } existing)
        {
            return Existing(existing, date, amount, payerName);
        }

        if (await submissions.FindAsync(token, SubmissionKind.Receipt, ct) is { } receiptId)
        {
            // 入金として登録済み（同じファイルの流し直しで、入金残が減ったために「迷う」判定になった場合など）。預けずに、登録済みとして返す。
            var receipt = await db.Receipts.AsNoTracking().Where(r => r.Id == receiptId).Select(r => new { r.ReceiptNumber, r.ReceiptDate }).SingleAsync(ct);
            if (receipt.ReceiptDate != date)
            {
                throw new ConcurrencyException("この送信番号では、別の内容の入金がすでに登録されています。送信番号を見直してください。");
            }

            return new UnmatchedReceiptDeposit(null, false, true, receipt.ReceiptNumber);
        }

        if (input.CandidateCustomerId is { } customerId
            && !(await db.Customers.AnyAsync(c => c.Id == customerId, ct) && await BillingCustomers.IsBillingCustomerAsync(db, customerId, ct)))
        {
            throw new DomainException("候補の請求先が見つからないか、入金を登録できる請求先ではありません。");
        }

        if (input.BankAccountId is { } accountId && !await db.BankAccounts.AnyAsync(a => a.Id == accountId, ct))
        {
            throw new DomainException("入金先の口座が見つかりません。");
        }

        var row = new UnmatchedReceipt
        {
            SubmissionToken = token,
            Source = input.Source.Trim(),
            LineNo = input.LineNo,
            ReceiptDate = date,
            Amount = amount,
            PayerName = payerName,
            NormalizedName = normalizedName,
            CandidateCustomerId = input.CandidateCustomerId,
            BankAccountId = input.BankAccountId,
            Reason = input.Reason?.Trim() ?? string.Empty,
        };
        db.UnmatchedReceipts.Add(row);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains(TokenIndexName, StringComparison.Ordinal) == true)
        {
            // ほぼ同時に同じ送信番号が届いて、先に預けられていた。
            var first = await FindByTokenAsync(token, ct) ?? throw new ConcurrencyException("もう一度、送信してください。", ex);
            return Existing(first, date, amount, payerName);
        }

        return new UnmatchedReceiptDeposit(row.Id, false);
    }

    /// <summary>未消込の入金を検索する（入金日の新しい順）。</summary>
    /// <param name="status">状態（指定なしは、すべて）。</param>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public async Task<PagedResult<UnmatchedReceiptListItem>> SearchAsync(UnmatchedReceiptStatus? status, int page, CancellationToken ct = default)
    {
        var query = db.UnmatchedReceipts.AsNoTracking().AsQueryable();
        if (status is { } value)
        {
            query = query.Where(r => r.Status == value);
        }

        return await query
            .OrderByDescending(r => r.ReceiptDate).ThenByDescending(r => r.Id)
            .Select(r => new UnmatchedReceiptListItem(
                r.Id, r.ReceiptDate, r.Amount, r.PayerName, r.Source,
                db.Customers.Where(c => c.Id == r.CandidateCustomerId).Select(c => c.Code).FirstOrDefault(),
                db.Customers.Where(c => c.Id == r.CandidateCustomerId).Select(c => c.Name).FirstOrDefault(),
                r.Reason, r.Status, r.ReceiptId,
                db.Receipts.Where(x => x.Id == r.ReceiptId).Select(x => x.ReceiptNumber).FirstOrDefault(),
                r.Note))
            .ToPagedResultAsync(page, cancellationToken: ct);
    }

    /// <summary>未消込の入金を読む（表示用）。</summary>
    /// <param name="id">未消込の入金の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>未消込の入金。</returns>
    /// <exception cref="NotFoundException">見つからないとき。</exception>
    public async Task<UnmatchedReceipt> GetAsync(int id, CancellationToken ct = default)
        => await db.UnmatchedReceipts.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw NotFoundException.For<UnmatchedReceipt>(id);

    /// <summary>
    /// 確定の入力（入金の登録画面に渡す初期値）を作る。送信番号は預かった送信番号、請求先は候補、明細は振込の1行（金額と口座は預かった内容）。
    /// </summary>
    /// <param name="id">未消込の入金の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入金の入力の初期値と、振込人名。</returns>
    /// <exception cref="NotFoundException">見つからないとき。</exception>
    /// <exception cref="DomainException">未確定でないとき。</exception>
    public async Task<(ReceiptInput Input, UnmatchedReceipt Row)> PrepareConfirmAsync(int id, CancellationToken ct = default)
    {
        var row = await FindAsync(id, ct);
        if (row.Status != UnmatchedReceiptStatus.Pending)
        {
            throw new DomainException("この入金は、すでに確定または却下されています。");
        }

        var categoryId = await db.LineCategories.AsNoTracking()
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.BankTransfer && c.IsActive)
            .OrderBy(c => c.Code).Select(c => (int?)c.Id).FirstOrDefaultAsync(ct);
        var input = new ReceiptInput
        {
            SubmissionToken = row.SubmissionToken,
            CustomerId = row.CandidateCustomerId,
            ReceiptDate = row.ReceiptDate,
            Note = row.PayerName.Length <= 200 ? row.PayerName : row.PayerName[..200],
            Lines = [new ReceiptLineInput { LineCategoryId = categoryId, Amount = row.Amount, BankAccountId = row.BankAccountId }],
        };
        return (input, row);
    }

    /// <summary>
    /// 確定の前に、確定できる状態か（却下されていないか、確定済みなら同じ請求先か）と、「この名前を覚える」ができるか（同じ正規化した名前が、別の請求先に登録されていないか）を確かめる。
    /// </summary>
    /// <param name="id">未消込の入金の Id。</param>
    /// <param name="customerId">確定する請求先。</param>
    /// <param name="remember">この振込人名を覚えるか。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入金の登録に使う送信番号（預かった送信番号。画面から送られた値は使わない）。</returns>
    /// <exception cref="DomainException">確定できないとき。</exception>
    public async Task<Guid> EnsureCanConfirmAsync(int id, int? customerId, bool remember, CancellationToken ct = default)
    {
        var row = await FindAsync(id, ct);
        if (row.Status == UnmatchedReceiptStatus.Rejected)
        {
            throw new DomainException("この入金は、すでに却下されています。");
        }

        // 確定済みの再送は通すが、別の請求先での確定は断る（別の請求先の振込名義を覚えてしまわないように）。
        if (row.Status == UnmatchedReceiptStatus.Confirmed && row.ReceiptId is { } receiptId
            && await db.Receipts.AsNoTracking().Where(r => r.Id == receiptId).Select(r => (int?)r.CustomerId).FirstOrDefaultAsync(ct) != customerId)
        {
            throw new DomainException("この入金は、すでに別の請求先の入金として確定しています。");
        }

        if (remember && customerId is { } target)
        {
            await EnsureAliasAvailableAsync(row.NormalizedName, target, ct);
        }

        return row.SubmissionToken;
    }

    /// <summary>確定にする（入金は登録済み）。「この名前を覚える」を選んでいれば、登録した入金の請求先の振込名義として登録する。</summary>
    /// <param name="id">未消込の入金の Id。</param>
    /// <param name="receiptId">登録した入金の Id。</param>
    /// <param name="remember">この振込人名を覚えるか。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task ConfirmAsync(int id, int receiptId, bool remember, CancellationToken ct = default)
    {
        var row = await FindAsync(id, ct);
        // 振込名義の請求先は、画面から送られた値ではなく、実際に登録された入金の請求先にする。
        var customerId = await db.Receipts.AsNoTracking().Where(r => r.Id == receiptId).Select(r => r.CustomerId).SingleAsync(ct);
        row.Confirm(receiptId, timeProvider.GetUtcNow().UtcDateTime, currentUser.UserName);
        if (remember)
        {
            await EnsureAliasAvailableAsync(row.NormalizedName, customerId, ct);
            if (!await db.CustomerPayerAliases.AnyAsync(a => a.NormalizedName == row.NormalizedName, ct))
            {
                db.CustomerPayerAliases.Add(new CustomerPayerAlias { CustomerId = customerId, PayerName = row.PayerName, NormalizedName = row.NormalizedName });
            }
        }

        await SaveAsync(ct);
    }

    /// <summary>却下する（入金として登録しない）。その送信番号の入金がすでに登録されているときは、却下できない（確定だけが残っている状態なので、確定する）。</summary>
    /// <param name="id">未消込の入金の Id。</param>
    /// <param name="note">却下の理由。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    /// <exception cref="DomainException">却下できないとき。</exception>
    public async Task RejectAsync(int id, string? note, CancellationToken ct = default)
    {
        var row = await FindAsync(id, ct);
        if (row.Status == UnmatchedReceiptStatus.Pending && await submissions.FindAsync(row.SubmissionToken, SubmissionKind.Receipt, ct) is not null)
        {
            throw new DomainException("この入金は、すでに入金として登録されています。却下できません。確定の操作で、確定にしてください。");
        }

        row.Reject(note, timeProvider.GetUtcNow().UtcDateTime, currentUser.UserName);
        await SaveAsync(ct);
    }

    /// <summary>
    /// 預かった送信番号で、入金が（バッチの登録 API で）登録されるとき、その預かりが人に却下されていないことを確かめる。
    /// </summary>
    /// <param name="token">送信番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    /// <exception cref="ConcurrencyException">その送信番号の預かりを、人が却下しているとき。</exception>
    public async Task EnsureNotRejectedAsync(Guid token, CancellationToken ct = default)
    {
        if (await db.UnmatchedReceipts.AsNoTracking().AnyAsync(r => r.SubmissionToken == token && r.Status == UnmatchedReceiptStatus.Rejected, ct))
        {
            throw new ConcurrencyException("この送信番号の入金は、未消込の入金として人が却下しています。登録しません。");
        }
    }

    /// <summary>
    /// 預かった送信番号で、入金が（バッチの登録 API で）登録されたとき、預かりを確定にする。未確定の預かりがなければ、何もしない。
    /// 確定にできなかったとき（同時に却下された、など）は、何もしない（入金は登録できているので、預かりは未確定のまま残り、画面から確定できる）。
    /// </summary>
    /// <param name="token">送信番号。</param>
    /// <param name="receiptId">登録した入金の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task ResolveByTokenAsync(Guid token, int receiptId, CancellationToken ct = default)
    {
        var row = await db.UnmatchedReceipts.SingleOrDefaultAsync(r => r.SubmissionToken == token && r.Status == UnmatchedReceiptStatus.Pending, ct);
        if (row is null)
        {
            return;
        }

        try
        {
            row.Confirm(receiptId, timeProvider.GetUtcNow().UtcDateTime, currentUser.UserName);
            await SaveAsync(ct);
        }
        catch (ConcurrencyException)
        {
            // 入金の登録は済んでいるので、ここの失敗で、登録の応答を失敗にしない。
        }
    }

    /// <summary>振込名義を、請求先の名称つきで一覧にする（正規化した名前の順）。</summary>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public async Task<PagedResult<PayerAliasListItem>> AliasesAsync(int page, CancellationToken ct = default)
        => await db.CustomerPayerAliases.AsNoTracking()
            .OrderBy(a => a.NormalizedName)
            .Select(a => new PayerAliasListItem(
                a.Id, a.PayerName, a.NormalizedName,
                db.Customers.Where(c => c.Id == a.CustomerId).Select(c => c.Code).FirstOrDefault() ?? string.Empty,
                db.Customers.Where(c => c.Id == a.CustomerId).Select(c => c.Name).FirstOrDefault() ?? string.Empty))
            .ToPagedResultAsync(page, cancellationToken: ct);

    /// <summary>間違って覚えた振込名義を削除する（次回から、その名前では請求先を特定できなくなる）。</summary>
    /// <param name="id">振込名義の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    /// <exception cref="NotFoundException">見つからないとき。</exception>
    public async Task DeleteAliasAsync(int id, CancellationToken ct = default)
    {
        var alias = await db.CustomerPayerAliases.SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw NotFoundException.For<CustomerPayerAlias>(id);
        db.CustomerPayerAliases.Remove(alias);
        await SaveAsync(ct);
    }

    /// <summary>同じ送信番号で預けてある内容と、同じものかを確かめて、預かり済みの結果を返す。</summary>
    /// <param name="existing">預かり済みの入金。</param>
    /// <param name="date">今回の入金日。</param>
    /// <param name="amount">今回の入金額。</param>
    /// <param name="payerName">今回の振込人名。</param>
    /// <returns>預かり済みの結果。</returns>
    private static UnmatchedReceiptDeposit Existing(UnmatchedReceipt existing, DateOnly date, decimal amount, string payerName)
    {
        // 送信番号が重なった（別の入金に同じ番号を付けた、送り側の不具合など）ときに、黙って「預かり済み」にして入金を落とさない。
        if (existing.ReceiptDate != date || existing.Amount != amount || existing.PayerName != payerName)
        {
            throw new ConcurrencyException("この送信番号では、別の内容の入金がすでに預けられています。送信番号を見直してください。");
        }

        return new UnmatchedReceiptDeposit(existing.Id, true);
    }

    /// <summary>同じ正規化した振込人名が、別の請求先に登録されていないことを確かめる。</summary>
    /// <param name="normalizedName">正規化した振込人名。</param>
    /// <param name="customerId">登録しようとする請求先。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task EnsureAliasAvailableAsync(string normalizedName, int customerId, CancellationToken ct)
    {
        var owner = await db.CustomerPayerAliases.AsNoTracking().Where(a => a.NormalizedName == normalizedName).Select(a => (int?)a.CustomerId).FirstOrDefaultAsync(ct);
        if (owner is { } other && other != customerId)
        {
            throw new DomainException($"この振込人名（{normalizedName}）は、すでに別の請求先の振込名義として登録されています。");
        }
    }

    /// <summary>送信番号で預かりを探す。</summary>
    /// <param name="token">送信番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>預かり（なければ null）。</returns>
    private Task<UnmatchedReceipt?> FindByTokenAsync(Guid token, CancellationToken ct)
        => db.UnmatchedReceipts.AsNoTracking().SingleOrDefaultAsync(r => r.SubmissionToken == token, ct);

    /// <summary>未消込の入金を、更新できる状態で読む。</summary>
    /// <param name="id">未消込の入金の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>未消込の入金。</returns>
    private async Task<UnmatchedReceipt> FindAsync(int id, CancellationToken ct)
        => await db.UnmatchedReceipts.SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw NotFoundException.For<UnmatchedReceipt>(id);

    /// <summary>変更を保存し、同時更新や振込名義の重複は、競合として扱う。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains(AliasIndexName, StringComparison.Ordinal) == true)
        {
            throw new ConcurrencyException("同じ振込人名が、先に別の操作で振込名義として登録されました。もう一度、確かめてください。", ex);
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_", StringComparison.Ordinal) == true)
        {
            throw new ConcurrencyException("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。", ex);
        }
    }
}
