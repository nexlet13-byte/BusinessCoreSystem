using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Common;

/// <summary>
/// 二重登録の防止。登録画面の送信番号を伝票と同じ保存で記録し、同じ番号の2回目は登録せずに登録済みの伝票を返す。
/// 送信番号がない（画面を通さない）送信は、制限しない。
/// </summary>
/// <param name="db">データベース。</param>
public sealed class SubmissionGuard(IAppDbContext db)
{
    /// <summary>送信番号の一意インデックス名。</summary>
    private const string IndexName = "IX_SubmissionRecords_Token";

    /// <summary>この送信番号で登録済みの伝票の Id。なければ null。</summary>
    /// <param name="token">送信番号。</param>
    /// <param name="kind">伝票の種類。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録済みの伝票の Id（なければ null）。</returns>
    public async Task<int?> FindAsync(Guid? token, SubmissionKind kind, CancellationToken ct = default)
    {
        if (token is not { } value)
        {
            return null;
        }

        var number = await db.SubmissionRecords.AsNoTracking()
            .Where(r => r.Token == value && r.Kind == kind)
            .Select(r => r.DocumentNumber)
            .FirstOrDefaultAsync(ct);
        if (number is null)
        {
            return null;
        }

        return kind switch
        {
            SubmissionKind.SalesOrder => await db.SalesOrders.AsNoTracking().Where(o => o.OrderNumber == number).Select(o => (int?)o.Id).FirstOrDefaultAsync(ct),
            SubmissionKind.SalesSlip => await db.SalesSlips.AsNoTracking().Where(s => s.SlipNumber == number).Select(s => (int?)s.Id).FirstOrDefaultAsync(ct),
            SubmissionKind.InventoryOpening => await db.InventoryOpenings.AsNoTracking().Where(o => o.OpeningNumber == number).Select(o => (int?)o.Id).FirstOrDefaultAsync(ct),
            SubmissionKind.PurchaseOrder => await db.PurchaseOrders.AsNoTracking().Where(o => o.OrderNumber == number).Select(o => (int?)o.Id).FirstOrDefaultAsync(ct),
            SubmissionKind.Receiving => await db.Receivings.AsNoTracking().Where(o => o.ReceivingNumber == number).Select(o => (int?)o.Id).FirstOrDefaultAsync(ct),
            SubmissionKind.SupplierInvoice => await db.SupplierInvoices.AsNoTracking().Where(o => o.InvoiceNumber == number).Select(o => (int?)o.Id).FirstOrDefaultAsync(ct),
            SubmissionKind.PurchaseReturn => await db.PurchaseReturns.AsNoTracking().Where(o => o.ReturnNumber == number).Select(o => (int?)o.Id).FirstOrDefaultAsync(ct),
            _ => await db.Receipts.AsNoTracking().Where(r => r.ReceiptNumber == number).Select(r => (int?)r.Id).FirstOrDefaultAsync(ct),
        };
    }

    /// <summary>伝票の保存と一緒に、送信番号を記録する。</summary>
    /// <param name="token">送信番号。</param>
    /// <param name="kind">伝票の種類。</param>
    /// <param name="documentNumber">登録した伝票の番号。</param>
    public void Record(Guid? token, SubmissionKind kind, string documentNumber)
    {
        if (token is { } value)
        {
            db.SubmissionRecords.Add(new SubmissionRecord { Token = value, Kind = kind, DocumentNumber = documentNumber });
        }
    }

    /// <summary>
    /// 保存して、伝票の Id を返す。ほぼ同時に同じ送信番号が届いて先に登録されていた場合は、先に登録された伝票の Id を返す。
    /// </summary>
    /// <param name="save">保存の処理。</param>
    /// <param name="token">送信番号。</param>
    /// <param name="kind">伝票の種類。</param>
    /// <param name="id">保存後の伝票の Id を返す処理。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>伝票の Id。</returns>
    public async Task<int> SaveAsync(Func<Task> save, Guid? token, SubmissionKind kind, Func<int> id, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(save);
        ArgumentNullException.ThrowIfNull(id);
        try
        {
            await save();
            return id();
        }
        catch (DbUpdateException ex) when (token is not null && ex.InnerException?.Message.Contains(IndexName, StringComparison.Ordinal) == true)
        {
            // 同じ送信番号が、ほかの種類の伝票（受注・売上・入金のうち別のもの）で使われていると、ここで見つからない。
            return await FindAsync(token, kind, ct) ?? throw new DomainException("この送信番号は、別の種類の登録ですでに使われています。");
        }
        catch (DomainException) when (token is not null)
        {
            // 同じ送信番号の2つ目が、1つ目の登録で変わった状態（在庫・受注残など）に当たって断られた。
            // 同じ送信番号がすでに登録されていれば、それは二重送信なので、登録済みの伝票を返す（なければ、本当の入力の誤り）。
            var registered = await FindAsync(token, kind, ct);
            if (registered is null)
            {
                throw;
            }

            return registered.Value;
        }
        catch (ConcurrencyException) when (token is not null)
        {
            // 出荷のように受注の行バージョンも更新する登録では、同じ送信番号の同時送信が、先に排他の競合になることがある。
            // 同じ送信番号がすでに登録されていれば、それは二重送信なので、登録済みの伝票を返す。
            var existing = await FindAsync(token, kind, ct);
            if (existing is null)
            {
                throw;
            }

            return existing.Value;
        }
    }
}
