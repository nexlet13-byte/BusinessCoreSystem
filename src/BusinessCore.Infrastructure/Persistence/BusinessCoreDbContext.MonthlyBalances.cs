using BusinessCore.Domain.Accounting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage;

namespace BusinessCore.Infrastructure.Persistence;

/// <summary>
/// 仕訳を保存するときに、月次残高を同じトランザクションで更新する部分。
/// 手順と理由は docs/design/06-architecture.md「月次残高の更新」。
/// </summary>
public partial class BusinessCoreDbContext
{
    /// <summary>月次残高の1行分の増減。</summary>
    /// <param name="AccountId">勘定科目の Id。</param>
    /// <param name="CustomerId">補助の得意先の Id（なしは 0）。</param>
    /// <param name="SupplierId">補助の仕入先の Id（なしは 0）。</param>
    /// <param name="MonthStart">月初の日付。</param>
    /// <param name="Debit">借方の増減。</param>
    /// <param name="Credit">貸方の増減。</param>
    private readonly record struct BalanceDelta(int AccountId, int CustomerId, int SupplierId, DateOnly MonthStart, decimal Debit, decimal Credit);

    /// <summary>
    /// 変更を保存する。追加される仕訳があれば、同じトランザクションで月次残高も更新する。
    /// 呼び出し側がすでにトランザクションを開いているときは、それに参加する（コミットと再試行は呼び出し側の責任。
    /// このとき <paramref name="acceptAllChangesOnSuccess"/> が true だと、呼び出し側のコミットより前に状態を確定する。EF の通常の保存と同じ扱い。
    /// 保存や月次残高の更新が失敗したら、呼び出し側は必ずトランザクションを巻き戻すこと。仕訳だけが書かれた状態が残るため）。
    /// トランザクションの最初に、月次残高の作り直しと待ち合わせる共有ロックを取る（<see cref="MonthlyBalanceLock"/>）。
    /// </summary>
    /// <param name="acceptAllChangesOnSuccess">成功したあとに、変更の追跡を「保存済み」にするか。</param>
    /// <param name="cancellationToken">キャンセルの通知。</param>
    /// <returns>保存した行数（月次残高の行は含まない）。</returns>
    /// <exception cref="InvalidOperationException">仕訳の変更・削除、既存の仕訳への明細の追加、月次残高の直接の変更があるとき。</exception>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ChangeTracker.DetectChanges();
        var numbers = NewJournalNumbers();
        if (numbers.Count == 0)
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        if (Database.CurrentTransaction is not null)
        {
            var joinedTemporary = TemporaryProperties();
            try
            {
                await MonthlyBalanceLock.AcquireSharedAsync(this, cancellationToken);
                var joined = await base.SaveChangesAsync(false, cancellationToken);
                await ApplyDeltasAsync(CollectDeltas(), cancellationToken);
                if (acceptAllChangesOnSuccess)
                {
                    ChangeTracker.AcceptAllChanges();
                }

                return joined;
            }
            catch
            {
                RestoreTemporary(joinedTemporary);
                throw;
            }
        }

        // 一過性の失敗で再試行されても仕訳が消えないよう、確定するまで変更の追跡を「保存済み」にしない。
        // コミットの結果が分からない失敗（サーバーでは確定済み）は、仕訳番号が DB にあるかで成功を判定する。
        // 失敗はコミットでも起きるので、仮の値に戻すのは、各試行の最初と、最終的な失敗のときに行う。
        var temporary = TemporaryProperties();
        int saved;
        try
        {
            saved = await Database.CreateExecutionStrategy().ExecuteInTransactionAsync(
                async ct =>
                {
                    RestoreTemporary(temporary);
                    await MonthlyBalanceLock.AcquireSharedAsync(this, ct);
                    var count = await base.SaveChangesAsync(false, ct);
                    await ApplyDeltasAsync(CollectDeltas(), ct);
                    return count;
                },
                async ct => await JournalsExistAsync(numbers, ct),
                cancellationToken);
        }
        catch
        {
            RestoreTemporary(temporary);
            throw;
        }

        if (acceptAllChangesOnSuccess)
        {
            ChangeTracker.AcceptAllChanges();
        }

        return saved;
    }

    /// <summary>
    /// 変更を保存する（同期版）。内容は <see cref="SaveChangesAsync(bool, CancellationToken)"/> と同じ。
    /// </summary>
    /// <param name="acceptAllChangesOnSuccess">成功したあとに、変更の追跡を「保存済み」にするか。</param>
    /// <returns>保存した行数（月次残高の行は含まない）。</returns>
    /// <exception cref="InvalidOperationException">仕訳の変更・削除、既存の仕訳への明細の追加、月次残高の直接の変更があるとき。</exception>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ChangeTracker.DetectChanges();
        var numbers = NewJournalNumbers();
        if (numbers.Count == 0)
        {
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        if (Database.CurrentTransaction is not null)
        {
            var joinedTemporary = TemporaryProperties();
            try
            {
                MonthlyBalanceLock.AcquireShared(this);
                var joined = base.SaveChanges(false);
                ApplyDeltas(CollectDeltas());
                if (acceptAllChangesOnSuccess)
                {
                    ChangeTracker.AcceptAllChanges();
                }

                return joined;
            }
            catch
            {
                RestoreTemporary(joinedTemporary);
                throw;
            }
        }

        var temporary = TemporaryProperties();
        int saved;
        try
        {
            saved = Database.CreateExecutionStrategy().ExecuteInTransaction(
                () =>
                {
                    RestoreTemporary(temporary);
                    MonthlyBalanceLock.AcquireShared(this);
                    var count = base.SaveChanges(false);
                    ApplyDeltas(CollectDeltas());
                    return count;
                },
                () => JournalsExist(numbers));
        }
        catch
        {
            RestoreTemporary(temporary);
            throw;
        }

        if (acceptAllChangesOnSuccess)
        {
            ChangeTracker.AcceptAllChanges();
        }

        return saved;
    }

    /// <summary>
    /// 追加される仕訳の番号を返す。仕訳は追加のみという前提が崩れていないことも、ここで確かめる。
    /// </summary>
    /// <returns>追加される仕訳の番号。なければ空。</returns>
    /// <exception cref="InvalidOperationException">仕訳・仕訳明細の変更や削除、既存の仕訳への明細の追加、月次残高の直接の変更、円未満の端数のある金額があるとき。</exception>
    private List<string> NewJournalNumbers()
    {
        var entries = ChangeTracker.Entries().ToList();
        var newJournals = entries.Where(e => e.State == EntityState.Added).Select(e => e.Entity).OfType<JournalEntry>().ToList();
        var newLines = new HashSet<JournalLine>(newJournals.SelectMany(j => j.Lines), ReferenceEqualityComparer.Instance);

        foreach (var entry in entries)
        {
            switch (entry.Entity)
            {
                case JournalEntry:
                    EnsureNotChanged(entry);
                    break;
                case JournalLine line:
                    EnsureNotChanged(entry);
                    if (entry.State == EntityState.Added && !newLines.Contains(line))
                    {
                        throw new InvalidOperationException("既存の仕訳に明細は追加できません。訂正は赤仕訳（Reverse）で行います。");
                    }

                    break;
                case MonthlyBalance:
                    if (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                    {
                        throw new InvalidOperationException("月次残高は仕訳の保存の中で更新されます。直接は変更できません。");
                    }

                    break;
            }
        }

        // 月次残高は円単位。仕訳明細は行ごとに円単位に丸めて保存されるので、行ごとに端数がないことを、書き込みの前に確かめる。
        if (newJournals.SelectMany(j => j.Lines).Any(l => l.Debit != decimal.Truncate(l.Debit) || l.Credit != decimal.Truncate(l.Credit)))
        {
            throw new InvalidOperationException("仕訳の金額は円単位でなければなりません（月次残高と仕訳明細の丸めが食い違うため）。");
        }

        return newJournals.Select(j => j.EntryNumber).ToList();
    }

    /// <summary>仕訳・仕訳明細が、変更・削除でないことを確かめる。</summary>
    /// <param name="entry">調べる項目。</param>
    /// <exception cref="InvalidOperationException">変更または削除のとき。</exception>
    private static void EnsureNotChanged(EntityEntry entry)
    {
        if (entry.State is EntityState.Modified or EntityState.Deleted)
        {
            throw new InvalidOperationException("仕訳は追加のみです。変更・削除はできません（訂正は赤仕訳で行います）。");
        }
    }

    /// <summary>
    /// 追加される仕訳から、月次残高の増減を (科目, 得意先, 仕入先, 月) ごとに集計する。再試行のたびに作り直す。
    /// </summary>
    /// <returns>(科目, 得意先, 仕入先, 月) の順に並べた増減。</returns>
    private List<BalanceDelta> CollectDeltas()
    {
        return ChangeTracker.Entries<JournalEntry>()
            .Where(e => e.State == EntityState.Added)
            .SelectMany(e => e.Entity.Lines.Select(l => (Entry: e.Entity, Line: l)))
            .GroupBy(x => (x.Line.AccountId, CustomerId: x.Line.CustomerId ?? MonthlyBalance.NoCustomer, SupplierId: x.Line.SupplierId ?? MonthlyBalance.NoSupplier, Month: new DateOnly(x.Entry.EntryDate.Year, x.Entry.EntryDate.Month, 1)))
            .Select(g => new BalanceDelta(g.Key.AccountId, g.Key.CustomerId, g.Key.SupplierId, g.Key.Month, g.Sum(x => x.Line.Debit), g.Sum(x => x.Line.Credit)))
            .OrderBy(d => d.AccountId).ThenBy(d => d.CustomerId).ThenBy(d => d.SupplierId).ThenBy(d => d.MonthStart)
            .ToList();
    }

    /// <summary>
    /// 増減を月次残高に反映する。行ごとに「あれば足す、なければ作る」。
    /// 範囲ロック付きで探すので、同じ行を同時に作ろうとしても重複しない。
    /// </summary>
    /// <param name="deltas">一意索引の順に並べた増減（並列の登録とロックの順番をそろえてデッドロックを避ける）。</param>
    /// <param name="cancellationToken">キャンセルの通知。</param>
    /// <returns>完了を表すタスク。</returns>
    private async Task ApplyDeltasAsync(List<BalanceDelta> deltas, CancellationToken cancellationToken)
    {
        foreach (var d in deltas)
        {
            var updated = await Database.ExecuteSqlAsync(
                $"UPDATE [MonthlyBalances] WITH (UPDLOCK, SERIALIZABLE) SET [Debit] = [Debit] + {d.Debit}, [Credit] = [Credit] + {d.Credit} WHERE [AccountId] = {d.AccountId} AND [CustomerId] = {d.CustomerId} AND [SupplierId] = {d.SupplierId} AND [MonthStart] = {d.MonthStart}",
                cancellationToken);
            if (updated == 0)
            {
                await Database.ExecuteSqlAsync(
                    $"INSERT INTO [MonthlyBalances] ([MonthStart], [AccountId], [CustomerId], [SupplierId], [Debit], [Credit]) VALUES ({d.MonthStart}, {d.AccountId}, {d.CustomerId}, {d.SupplierId}, {d.Debit}, {d.Credit})",
                    cancellationToken);
            }
        }
    }

    /// <summary>増減を月次残高に反映する（同期版。内容は <see cref="ApplyDeltasAsync"/> と同じ）。</summary>
    /// <param name="deltas">一意索引の順に並べた増減。</param>
    private void ApplyDeltas(List<BalanceDelta> deltas)
    {
        foreach (var d in deltas)
        {
            var updated = Database.ExecuteSql(
                $"UPDATE [MonthlyBalances] WITH (UPDLOCK, SERIALIZABLE) SET [Debit] = [Debit] + {d.Debit}, [Credit] = [Credit] + {d.Credit} WHERE [AccountId] = {d.AccountId} AND [CustomerId] = {d.CustomerId} AND [SupplierId] = {d.SupplierId} AND [MonthStart] = {d.MonthStart}");
            if (updated == 0)
            {
                Database.ExecuteSql(
                    $"INSERT INTO [MonthlyBalances] ([MonthStart], [AccountId], [CustomerId], [SupplierId], [Debit], [Credit]) VALUES ({d.MonthStart}, {d.AccountId}, {d.CustomerId}, {d.SupplierId}, {d.Debit}, {d.Credit})");
            }
        }
    }

    /// <inheritdoc/>
    public async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation, Func<CancellationToken, Task<bool>> committed, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(committed);
        if (Database.CurrentTransaction is not null)
        {
            // すでにトランザクションの中なら、それに参加する（コミットと再試行は外側の責任）。
            return await operation(cancellationToken);
        }

        var attempts = 0;
        return await Database.CreateExecutionStrategy().ExecuteInTransactionAsync(
            async ct =>
            {
                // 再試行では、前の試行で追跡に残った変更を捨ててから、最初からやり直す。
                if (attempts++ > 0)
                {
                    ChangeTracker.Clear();
                }

                await MonthlyBalanceLock.AcquireSharedAsync(this, ct);
                return await operation(ct);
            },
            committed,
            cancellationToken);
    }

    /// <summary>
    /// コミットの結果が分からない失敗のあとで、保存が確定していたかを調べる（仕訳番号が DB にあるか）。
    /// </summary>
    /// <param name="numbers">追加した仕訳の番号。</param>
    /// <param name="cancellationToken">キャンセルの通知。</param>
    /// <returns>すべての仕訳が DB にあれば true。</returns>
    private async Task<bool> JournalsExistAsync(List<string> numbers, CancellationToken cancellationToken)
        => await Set<JournalEntry>().AsNoTracking().CountAsync(j => numbers.Contains(j.EntryNumber), cancellationToken) == numbers.Count;

    /// <summary>コミットの結果が分からない失敗のあとで、保存が確定していたかを調べる（同期版）。</summary>
    /// <param name="numbers">追加した仕訳の番号。</param>
    /// <returns>すべての仕訳が DB にあれば true。</returns>
    private bool JournalsExist(List<string> numbers)
        => Set<JournalEntry>().AsNoTracking().Count(j => numbers.Contains(j.EntryNumber)) == numbers.Count;

    /// <summary>追加・更新の対象で、いま「仮の値」になっているプロパティ（保存前に DB が採番する主キーと、それを指す外部キー）を控える。</summary>
    /// <returns>仮の値のプロパティ。</returns>
    private List<PropertyEntry> TemporaryProperties()
        => ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified)
            .SelectMany(e => e.Properties)
            .Where(p => p.IsTemporary)
            .ToList();

    /// <summary>
    /// 失敗して巻き戻したとき、保存の前に仮の値だったプロパティを仮の値に戻す。
    /// 戻さないと、再試行で仕訳は新しい Id で入るのに、明細や既存の行の参照は古い Id を指したまま保存される
    /// （DB の外部キー制約がないのでエラーにならず、参照切れが残る）。
    /// </summary>
    /// <param name="temporary">保存の前に仮の値だったプロパティ。</param>
    private static void RestoreTemporary(List<PropertyEntry> temporary)
    {
        foreach (var property in temporary)
        {
            property.IsTemporary = true;
        }
    }
}
