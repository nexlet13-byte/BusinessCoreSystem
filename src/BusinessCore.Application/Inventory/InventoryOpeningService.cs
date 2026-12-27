using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Accounting;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Inventory;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Inventory;

/// <summary>開始在庫の明細の入力。</summary>
public sealed class InventoryOpeningLineInput
{
    /// <summary>商品の Id。</summary>
    [Display(Name = "商品")]
    public int? ProductId { get; set; }

    /// <summary>数量（基準単位）。</summary>
    [Display(Name = "数量")]
    [Range(typeof(decimal), "0", "999999999", ErrorMessage = "{0}は0以上の数で入力してください。")]
    public decimal? Quantity { get; set; }

    /// <summary>評価額（円）。</summary>
    [Display(Name = "評価額")]
    [Range(typeof(decimal), "0", "999999999999", ErrorMessage = "{0}は0以上の円単位で入力してください。")]
    public decimal? Amount { get; set; }

    /// <summary>商品も数量も評価額も空の行か（登録するときに取り除く）。</summary>
    public bool IsBlank => ProductId is null && Quantity is null && Amount is null;
}

/// <summary>開始在庫の入力内容。</summary>
public sealed class InventoryOpeningInput
{
    /// <summary>二重登録を防ぐ送信番号（登録画面を開くたびに発行する）。</summary>
    public Guid? SubmissionToken { get; set; }

    /// <summary>倉庫の Id。</summary>
    [Display(Name = "倉庫")]
    [Required(ErrorMessage = "{0}を選択してください。")]
    public int? WarehouseId { get; set; }

    /// <summary>基準日。</summary>
    [Display(Name = "基準日")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Date)]
    public DateOnly? OpeningDate { get; set; }

    /// <summary>備考。</summary>
    [Display(Name = "備考")]
    [StringLength(InventoryOpening.NoteMaxLength, ErrorMessage = "{0}は{1}文字以内で入力してください。")]
    public string? Note { get; set; }

    /// <summary>明細。</summary>
    public List<InventoryOpeningLineInput> Lines { get; set; } = [];
}

/// <summary>開始在庫の一覧の1行。</summary>
/// <param name="Id">開始在庫の Id。</param>
/// <param name="OpeningNumber">開始在庫番号。</param>
/// <param name="OpeningDate">基準日。</param>
/// <param name="WarehouseName">倉庫名（コード付き）。</param>
/// <param name="TotalAmount">評価額の合計。</param>
/// <param name="LineCount">明細の件数。</param>
/// <param name="Status">状態。</param>
public sealed record InventoryOpeningListItem(
    int Id, string OpeningNumber, DateOnly OpeningDate, string WarehouseName, decimal TotalAmount, int LineCount, InventoryOpeningStatus Status);

/// <summary>開始在庫の明細の表示内容。</summary>
/// <param name="LineNo">行番号。</param>
/// <param name="ProductCode">商品コード。</param>
/// <param name="ProductName">商品名。</param>
/// <param name="UnitName">基準単位の名称。</param>
/// <param name="Quantity">数量。</param>
/// <param name="Amount">評価額。</param>
public sealed record InventoryOpeningLineView(int LineNo, string ProductCode, string ProductName, string UnitName, decimal Quantity, decimal Amount);

/// <summary>開始在庫の詳細。</summary>
/// <param name="Opening">開始在庫。</param>
/// <param name="WarehouseName">倉庫名（コード付き）。</param>
/// <param name="Lines">明細。</param>
/// <param name="Journal">登録の仕訳。</param>
/// <param name="CancelJournal">取消の仕訳（取り消していなければ null）。</param>
/// <param name="RowVersion">行バージョン。</param>
public sealed record InventoryOpeningDetail(
    InventoryOpening Opening, string WarehouseName, IReadOnlyList<InventoryOpeningLineView> Lines, JournalView? Journal, JournalView? CancelJournal,
    string RowVersion);

/// <summary>
/// 開始在庫の登録・取消・照会。前のシステムから引き継ぐ在庫を、倉庫と基準日を決めて複数の商品をまとめて登録する。
/// 登録すると、在庫（商品 × 倉庫）と受払に入り、仕訳「商品／開始残高」を作る。取り消すと、在庫を戻し、赤仕訳を作る。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="numbers">伝票番号の採番。</param>
/// <param name="ledger">在庫の台帳。</param>
/// <param name="submissions">二重登録の防止。</param>
/// <param name="journals">仕訳の表示。</param>
/// <param name="timeProvider">現在日時。</param>
public sealed class InventoryOpeningService(
    IAppDbContext db, IDocumentNumberGenerator numbers, IInventoryLedger ledger, SubmissionGuard submissions, JournalService journals,
    TimeProvider timeProvider)
{
    /// <summary>一覧の1ページの件数。</summary>
    private const int PageSize = 20;

    /// <summary>基準日の下限。</summary>
    private static readonly DateOnly EarliestDate = new(2000, 1, 1);

    /// <summary>開始在庫の一覧を、新しい順で返す（取り消したものを含む）。</summary>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public async Task<PagedResult<InventoryOpeningListItem>> SearchAsync(int page, CancellationToken ct = default)
        => await (from o in db.InventoryOpenings.AsNoTracking()
                  join w in db.Warehouses.AsNoTracking() on o.WarehouseId equals w.Id
                  orderby o.OpeningDate descending, o.Id descending
                  select new InventoryOpeningListItem(
                      o.Id, o.OpeningNumber, o.OpeningDate, w.Code + " " + w.Name, o.TotalAmount, o.Lines.Count, o.Status))
            .ToPagedResultAsync(page, PageSize, ct);

    /// <summary>開始在庫の詳細を返す。</summary>
    /// <param name="id">開始在庫の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>詳細。</returns>
    /// <exception cref="NotFoundException">開始在庫がないとき。</exception>
    public async Task<InventoryOpeningDetail> GetAsync(int id, CancellationToken ct = default)
    {
        var opening = await db.InventoryOpenings.AsNoTracking()
            .Include(o => o.Lines).Include(o => o.JournalEntry!).ThenInclude(j => j.Lines)
            .Include(o => o.CancelJournalEntry!).ThenInclude(j => j.Lines)
            .SingleOrDefaultAsync(o => o.Id == id, ct)
            ?? throw NotFoundException.For<InventoryOpening>(id);
        var warehouse = await db.Warehouses.AsNoTracking().Where(w => w.Id == opening.WarehouseId).Select(w => w.Code + " " + w.Name).SingleAsync(ct);
        var productIds = opening.Lines.Select(l => l.ProductId).ToList();
        var products = await (from p in db.Products.AsNoTracking()
                              join u in db.Units.AsNoTracking() on p.UnitId equals u.Id
                              where productIds.Contains(p.Id)
                              select new { p.Id, p.Code, p.Name, UnitName = u.Name }).ToDictionaryAsync(p => p.Id, ct);
        var lines = opening.Lines.OrderBy(l => l.LineNo)
            .Select(l => new InventoryOpeningLineView(l.LineNo, products[l.ProductId].Code, products[l.ProductId].Name, products[l.ProductId].UnitName, l.Quantity, l.Amount))
            .ToList();
        var entries = new List<JournalEntry>();
        entries.Add(opening.JournalEntry!);
        if (opening.CancelJournalEntry is not null)
        {
            entries.Add(opening.CancelJournalEntry);
        }

        var views = await journals.ToViewsAsync(entries, ct);
        return new InventoryOpeningDetail(
            opening, warehouse, lines, views[0], views.Count > 1 ? views[1] : null, Convert.ToBase64String(opening.RowVersion));
    }

    /// <summary>
    /// 開始在庫を登録する。戻り値は開始在庫の Id。同じ送信番号の2回目は、登録せずに登録済みの Id を返す。
    /// </summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録した（または登録済みの）開始在庫の Id。</returns>
    /// <exception cref="DomainException">倉庫・商品・数量・評価額・基準日が正しくないとき。</exception>
    public async Task<int> CreateAsync(InventoryOpeningInput input, CancellationToken ct = default)
        => (await CreateAsync(input, InventoryOpening.MaxFormLines, ct)).Id;

    /// <summary>開始在庫を登録する（明細の行数の上限を指定する）。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="maxLines">明細の最大行数。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>開始在庫の Id と、同じ送信番号で登録済みだったか（このときは何も登録していない）。</returns>
    /// <exception cref="DomainException">倉庫・商品・数量・評価額・基準日が正しくないとき。</exception>
    private async Task<(int Id, bool AlreadyRegistered)> CreateAsync(InventoryOpeningInput input, int maxLines, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (await submissions.FindAsync(input.SubmissionToken, SubmissionKind.InventoryOpening, ct) is { } existing)
        {
            return (existing, true);
        }

        var warehouseId = input.WarehouseId ?? throw new DomainException("倉庫を選択してください。");
        var date = input.OpeningDate ?? throw new DomainException("基準日を入力してください。");
        if (date < EarliestDate || date > timeProvider.Today())
        {
            throw new DomainException("基準日には、2000年1月1日から今日までの日付を入力してください。");
        }

        var warehouse = await db.Warehouses.AsNoTracking().Where(w => w.Id == warehouseId).Select(w => new { w.Name, w.IsActive }).SingleOrDefaultAsync(ct)
            ?? throw new DomainException("倉庫を選択してください。");
        if (!warehouse.IsActive)
        {
            throw new DomainException("選択した倉庫は使えません。");
        }

        var specs = await SpecsAsync(input, maxLines, ct);
        var duplicated = await ActiveOpeningNumbersAsync(warehouseId, specs.Select(s => s.ProductId).ToList(), ct);
        if (specs.FindIndex(s => duplicated.ContainsKey(s.ProductId)) is >= 0 and var at)
        {
            throw new DomainException($"{at + 1}行目：この商品は、この倉庫に有効な開始在庫（{duplicated[specs[at].ProductId]}）があります。二重になるので、先に取り消してください。");
        }

        var accounts = await AccountsAsync(ct);
        var openingNumber = await numbers.NextAsync(DocumentType.InventoryOpening, ct);
        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);
        var note = input.Note;
        InventoryOpening? saved = null;

        var id = await submissions.SaveAsync(
            async () => await db.ExecuteInTransactionAsync(
                async token =>
                {
                    var opening = InventoryOpening.Register(
                        openingNumber, warehouseId, date, note, specs,
                        total => JournalEntry.Create(JournalSourceType.InventoryOpening, journalNumber, date, $"開始在庫（{warehouse.Name}）",
                        [
                            JournalLine.OfDebit(accounts[SystemAccountCodes.Merchandise], total),
                            JournalLine.OfCredit(accounts[SystemAccountCodes.OpeningBalance], total),
                        ]));
                    // 在庫の行は、商品の昇順で更新する（同時に登録・払出しても、行をロックする順番がそろう）。
                    foreach (var line in opening.Lines.OrderBy(l => l.ProductId))
                    {
                        await ledger.ReceiveAsync(
                            new InventoryMovementRequest(InventoryMovementKind.Opening, date, line.ProductId, warehouseId, openingNumber, line.LineNo),
                            line.Quantity, line.Amount, token);
                    }

                    db.InventoryOpenings.Add(opening);
                    submissions.Record(input.SubmissionToken, SubmissionKind.InventoryOpening, openingNumber);
                    await db.SaveChangesAsync(token);
                    saved = opening;
                    return 0;
                },
                async token => await db.JournalEntries.AnyAsync(j => j.EntryNumber == journalNumber, token),
                ct),
            input.SubmissionToken, SubmissionKind.InventoryOpening, () => saved!.Id, ct);
        // 同時の送信に負けたときは、先に登録された Id が返る（この処理の登録は取り消されている）。
        return (id, saved is null || saved.Id != id);
    }

    /// <summary>開始在庫を取り消す。登録した数量と評価額を在庫から引き、仕訳の赤仕訳を作る。</summary>
    /// <param name="id">開始在庫の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    /// <exception cref="DomainException">取消済み、または在庫が足りなくて戻せないとき。</exception>
    public async Task CancelAsync(int id, string rowVersion, CancellationToken ct = default)
    {
        var current = await db.InventoryOpenings.AsNoTracking().Where(o => o.Id == id).Select(o => o.Status).SingleOrDefaultAsync(ct);
        if (current == default)
        {
            throw NotFoundException.For<InventoryOpening>(id);
        }

        if (current != InventoryOpeningStatus.Active)
        {
            // 仕訳番号を使う前に確かめる（欠番を作らない）。
            throw new DomainException("この開始在庫は取り消し済みです。");
        }

        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);
        try
        {
            await db.ExecuteInTransactionAsync(
                async token =>
                {
                    var opening = await db.InventoryOpenings
                        .Include(o => o.Lines).Include(o => o.JournalEntry!).ThenInclude(j => j.Lines)
                        .SingleAsync(o => o.Id == id, token);
                    opening.Cancel(j => j.Reverse(journalNumber, opening.OpeningDate, $"開始在庫の取消（元 {j.EntryNumber}）"));
                    db.SetOriginalRowVersion(opening, rowVersion);
                    foreach (var line in opening.Lines.OrderBy(l => l.ProductId))
                    {
                        await ledger.RemoveAsync(
                            new InventoryMovementRequest(InventoryMovementKind.OpeningCancel, opening.OpeningDate, line.ProductId, opening.WarehouseId, opening.OpeningNumber, line.LineNo),
                            line.Quantity, line.Amount, token);
                    }

                    await db.SaveChangesAsync(token);
                    return 0;
                },
                async token => await db.JournalEntries.AnyAsync(j => j.EntryNumber == journalNumber, token),
                ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。", ex);
        }
        catch (DomainException)
        {
            // 同時に取り消した相手が先に在庫を戻したときは、在庫が足りないのではなく、取り消し済み。
            if (await db.InventoryOpenings.AsNoTracking().AnyAsync(o => o.Id == id && o.Status == InventoryOpeningStatus.Cancelled, ct))
            {
                throw new DomainException("この開始在庫は取り消し済みです。");
            }

            throw;
        }
    }

    /// <summary>取り込み用の雛形の CSV を作る。在庫を管理する（商品×倉庫）有効な商品を、コード順に並べる。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV ファイルの中身。</returns>
    public async Task<byte[]> TemplateAsync(CancellationToken ct = default)
    {
        var products = await db.Products.AsNoTracking()
            .Where(p => p.IsActive && p.InventoryControl == InventoryControl.ByWarehouse)
            .OrderBy(p => p.Code)
            .Select(p => new { p.Code, p.Name })
            .ToListAsync(ct);
        var rows = products.Select(p => (IEnumerable<string>)[Csv.Text(p.Code), Csv.Text(p.Name), string.Empty, string.Empty]);
        return Csv.Write(rows.Prepend(InventoryOpeningCsv.Header));
    }

    /// <summary>
    /// CSV の開始在庫を、1伝票で登録する。すべての行を確かめ、誤りが1行でもあれば登録しない。
    /// 数量と評価額が両方とも空（または0）の行は飛ばす。
    /// </summary>
    /// <param name="input">倉庫・基準日・備考・送信番号（明細は空でよい）。</param>
    /// <param name="content">CSV ファイルの中身。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>取り込みの結果。</returns>
    /// <exception cref="DomainException">ファイルの形式が正しくないとき、倉庫や基準日が正しくないとき、取り込む行がないとき。</exception>
    public async Task<InventoryOpeningImportResult> ImportAsync(InventoryOpeningInput input, byte[] content, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(content);
        var rows = ReadRows(content);
        var codes = rows.Skip(1)
            .Select(r => r.Count > 0 ? MasterLookupService.NormalizeCode(r[0]).TrimStart('\'') : string.Empty)
            .Where(c => c.Length > 0).Distinct().ToList();
        var products = await db.Products.AsNoTracking().Where(p => codes.Contains(p.Code))
            .Select(p => new { p.Id, p.Code, p.Name, p.InventoryControl, p.IsActive }).ToDictionaryAsync(p => p.Code, ct);
        var errors = new List<InventoryOpeningImportError>();
        var lines = new List<InventoryOpeningLineInput>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var skipped = 0;
        var existing = input.WarehouseId is { } warehouseId
            ? await ActiveOpeningNumbersAsync(warehouseId, products.Values.Select(p => p.Id).ToList(), ct)
            : [];

        for (var i = 1; i < rows.Count; i++)
        {
            var values = rows[i];
            // Excel で行を消すと、区切りだけの行が残ることがある。
            if (values.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            string Field(int index) => index < values.Count ? values[index] : string.Empty;
            var code = MasterLookupService.NormalizeCode(Field(0)).TrimStart('\'');
            var error = CheckRow(values, rows[0].Count, code, Field(1), Field(2), Field(3), products.GetValueOrDefault(code) is { } prod
                ? (prod.Id, prod.Name, prod.IsActive, prod.InventoryControl == InventoryControl.ByWarehouse)
                : null, seen, out var line, out var skip);
            if (skip)
            {
                skipped++;
            }
            else if (error is not null)
            {
                errors.Add(new InventoryOpeningImportError(i + 1, code, error));
            }
            else if (existing.TryGetValue(line!.ProductId!.Value, out var openingNumber))
            {
                errors.Add(new InventoryOpeningImportError(i + 1, code, $"この商品は、この倉庫に有効な開始在庫（{openingNumber}）があります。二重になるので、先に取り消してください。"));
            }
            else
            {
                lines.Add(line);
            }
        }

        if (errors.Count > 0)
        {
            return new InventoryOpeningImportResult(null, 0, skipped, errors, false);
        }

        if (lines.Count == 0)
        {
            throw new DomainException("取り込む行がありません。数量と評価額を入力してください。");
        }

        input.Lines = lines;
        var (id, already) = await CreateAsync(input, InventoryOpening.MaxLines, ct);
        return new InventoryOpeningImportResult(id, already ? 0 : lines.Count, skipped, errors, already);
    }

    /// <summary>CSV の1行を確かめて、明細にする。</summary>
    /// <param name="values">行の欄。</param>
    /// <param name="headerCount">見出しの欄の数。</param>
    /// <param name="code">商品コード。</param>
    /// <param name="nameText">商品名の欄（空でなければ、マスタの名称と照らす）。</param>
    /// <param name="quantityText">数量の欄。</param>
    /// <param name="amountText">評価額の欄。</param>
    /// <param name="product">商品（なければ null）。</param>
    /// <param name="seen">これまでに出た商品コード。</param>
    /// <param name="line">確かめられた明細（誤りや飛ばす行は null）。</param>
    /// <param name="skip">数量も評価額も空で、飛ばす行なら true。</param>
    /// <returns>誤りの理由。誤りがなければ null。</returns>
    private static string? CheckRow(
        IReadOnlyList<string> values, int headerCount, string code, string nameText, string quantityText, string amountText,
        (int Id, string Name, bool IsActive, bool ByWarehouse)? product, HashSet<string> seen, out InventoryOpeningLineInput? line, out bool skip)
    {
        line = null;
        skip = false;
        // 桁区切りのカンマが引用符で囲まれていないと、列がずれて違う金額になる。
        if (values.Count < InventoryOpeningCsv.Header.Count || values.Count > headerCount
            || values.Skip(InventoryOpeningCsv.Header.Count).Any(v => !string.IsNullOrWhiteSpace(v)))
        {
            return "列の数が見出しと違います。数量や評価額の桁区切りのカンマがある場合は、取り除いてください。";
        }

        if (!InventoryOpeningCsv.TryParseQuantity(quantityText, out var quantity))
        {
            return $"数量は数値（小数{MovingAverage.QuantityDecimalPlaces}桁まで）で入力してください。";
        }

        if (!OpeningBalanceCsv.TryParseAmount(amountText, out var amount))
        {
            return "評価額は数値で入力してください。";
        }

        if ((quantity ?? 0) == 0 && (amount ?? 0) == 0)
        {
            skip = true;
            return null;
        }

        if (!seen.Add(code))
        {
            return "同じ商品の行が、ファイルの中に2つあります。";
        }

        if (product is not { } found)
        {
            return "このコードの商品はありません（Excel で先頭の0が消えたり、日付に変わったりしていないか確認してください）。";
        }

        // Excel が 001 を 1 に直すなど、コードが別の商品に変わると、同じコードの別の商品に入ってしまう。商品名で気づけるようにする。
        var name = nameText.Trim().TrimStart('\'');
        if (name.Length > 0 && !string.Equals(name, found.Name, StringComparison.Ordinal))
        {
            return $"商品名がマスタと違います（マスタは「{found.Name}」）。Excel で商品コードが変わっていないか確認してください。";
        }

        if (!found.IsActive)
        {
            return "この商品は使えません。";
        }

        if (!found.ByWarehouse)
        {
            return "在庫を管理する商品（商品×倉庫）ではありません。";
        }

        if (quantity is not > 0 || !MovingAverage.IsValidQuantity(quantity.Value))
        {
            return $"数量は0より大きく、小数{MovingAverage.QuantityDecimalPlaces}桁までで入力してください。";
        }

        if (amount is null)
        {
            return "評価額を入力してください（評価額がない在庫は 0 と入力します）。";
        }

        if (!MovingAverage.IsValidAmount(amount.Value))
        {
            return "評価額は0以上の円単位で入力してください。";
        }

        line = new InventoryOpeningLineInput { ProductId = found.Id, Quantity = quantity, Amount = amount };
        return null;
    }

    /// <summary>CSV を行に分けて、ファイル全体の形式を確かめる。</summary>
    /// <param name="content">CSV ファイルの中身。</param>
    /// <returns>見出しを含む行の一覧。</returns>
    private static IReadOnlyList<IReadOnlyList<string>> ReadRows(byte[] content)
    {
        if (content.Length == 0)
        {
            throw new DomainException("取り込む CSV ファイルを選んでください。");
        }

        if (content.Length > InventoryOpeningCsv.MaxBytes)
        {
            throw new DomainException("ファイルが大きすぎます（1MB まで）。");
        }

        var rows = Csv.Parse(Csv.Decode(content));
        // Excel で右の列に触れてから保存すると、見出しの後ろに空の列が付く。
        var header = rows.Count == 0
            ? []
            : rows[0].Select(v => v.Trim()).Reverse().SkipWhile(v => v.Length == 0).Reverse();
        if (!header.SequenceEqual(InventoryOpeningCsv.Header))
        {
            throw new DomainException($"1行目の見出しが違います。雛形の見出し（{string.Join(",", InventoryOpeningCsv.Header)}）のまま取り込んでください。");
        }

        if (rows.Count - 1 > InventoryOpeningCsv.MaxRows)
        {
            throw new DomainException($"行が多すぎます（{InventoryOpeningCsv.MaxRows:N0}行まで）。ファイルを分けてください。");
        }

        return rows;
    }

    /// <summary>倉庫に、有効な開始在庫がすでにある商品を調べる（同じ商品をもう一度登録すると、在庫と仕訳が二重になる）。</summary>
    /// <param name="warehouseId">倉庫の Id。</param>
    /// <param name="productIds">調べる商品の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>商品の Id と、その有効な開始在庫の番号。</returns>
    private async Task<Dictionary<int, string>> ActiveOpeningNumbersAsync(int warehouseId, List<int> productIds, CancellationToken ct)
    {
        var found = await db.InventoryOpenings.AsNoTracking()
            .Where(o => o.WarehouseId == warehouseId && o.Status == InventoryOpeningStatus.Active)
            .SelectMany(o => o.Lines.Select(l => new { l.ProductId, o.OpeningNumber }))
            .Where(x => productIds.Contains(x.ProductId))
            .ToListAsync(ct);
        return found.GroupBy(x => x.ProductId).ToDictionary(g => g.Key, g => g.Min(x => x.OpeningNumber)!);
    }

    /// <summary>入力の明細を、登録できる形（空の行を除き、商品を確かめたもの）にする。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="maxLines">明細の最大行数。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>明細。</returns>
    /// <exception cref="DomainException">商品がない・在庫を管理しない・無効、数量や評価額が空のとき。</exception>
    private async Task<List<InventoryOpeningLineSpec>> SpecsAsync(InventoryOpeningInput input, int maxLines, CancellationToken ct)
    {
        var lines = input.Lines.Where(l => !l.IsBlank).ToList();
        if (lines.Count == 0 || lines.Count > maxLines)
        {
            throw new DomainException($"開始在庫の明細は1〜{maxLines:N0}行で入力してください（いまは{lines.Count:N0}行です）。CSV の場合は、ファイルを分けてください。");
        }

        var ids = lines.Where(l => l.ProductId is not null).Select(l => l.ProductId!.Value).Distinct().ToList();
        var products = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id))
            .Select(p => new { p.Id, p.InventoryControl, p.IsActive }).ToDictionaryAsync(p => p.Id, ct);
        var specs = new List<InventoryOpeningLineSpec>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var no = i + 1;
            if (line.ProductId is not { } productId || !products.TryGetValue(productId, out var product))
            {
                throw new DomainException($"{no}行目：商品を選択してください。");
            }

            if (!product.IsActive)
            {
                throw new DomainException($"{no}行目：選択した商品は使えません。");
            }

            if (product.InventoryControl != InventoryControl.ByWarehouse)
            {
                throw new DomainException($"{no}行目：在庫を管理する商品（商品×倉庫）を選択してください。");
            }

            specs.Add(new InventoryOpeningLineSpec(
                productId,
                line.Quantity ?? throw new DomainException($"{no}行目：数量を入力してください。"),
                line.Amount ?? throw new DomainException($"{no}行目：評価額を入力してください。")));
        }

        return specs;
    }

    /// <summary>仕訳に使う勘定科目（商品・開始残高）の Id を読み込む。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>勘定科目コードと Id。</returns>
    private async Task<Dictionary<string, int>> AccountsAsync(CancellationToken ct)
    {
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.Code == SystemAccountCodes.Merchandise || a.Code == SystemAccountCodes.OpeningBalance)
            .ToDictionaryAsync(a => a.Code, a => a.Id, ct);
        return accounts.Count == 2
            ? accounts
            : throw new DomainException("開始在庫に使う勘定科目（商品・開始残高）がありません。");
    }
}
