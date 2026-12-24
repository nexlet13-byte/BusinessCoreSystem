using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Sales;

/// <summary>輸出免税の取引かどうかと、商品の行の税区分を決め直すかどうか。</summary>
/// <param name="IsExport">輸出免税の取引か。</param>
/// <param name="Redecide">
/// 変更中の受注の、得意先か取引の値が保存した値と違うか。true なら、保存した受注の税区分を引き継がず、商品の今の区分から決め直す。
/// </param>
public readonly record struct ExportTrade(bool IsExport, bool Redecide = false)
{
    /// <summary>
    /// 商品の行の税区分を、取引に合わせて決める。標準・軽減の区分は、輸出免税の取引なら輸出免税になる。
    /// 不課税・非課税と、すでに輸出免税の区分は、そのまま。
    /// </summary>
    /// <param name="productCategory">基準にする区分（商品の区分か、保存した受注の区分）。</param>
    /// <returns>明細の税区分。</returns>
    public TaxCategory Decide(TaxCategory productCategory)
        => IsExport && productCategory.IsTaxable() ? TaxCategory.ExportExempt : productCategory;
}

/// <summary>入力した明細を、区分に応じて伝票の明細にする（受注と直接売上で共通）。商品の行の税区分は、ここで決める。</summary>
/// <param name="db">データベース。</param>
public sealed class LineSpecBuilder(IAppDbContext db)
{
    /// <summary>入力で選べる区分（コード順）。</summary>
    /// <param name="kind">伝票の種類。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>区分の一覧。</returns>
    public async Task<IReadOnlyList<LineCategory>> CategoriesAsync(SlipKind kind, CancellationToken ct = default)
        => await db.LineCategories.AsNoTracking()
            .Where(c => c.SlipKind == kind && c.IsActive)
            .OrderBy(c => c.Code)
            .ToListAsync(ct);

    /// <summary>
    /// 受注の変更で選べる区分。有効な区分に加えて、無効にした区分でも、変更前の明細がすでに使っているものは残す
    /// （既存の明細を残したまま変更できるように）。
    /// </summary>
    /// <param name="kind">伝票の種類。</param>
    /// <param name="existing">変更前の明細。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>区分の一覧。</returns>
    public async Task<IReadOnlyList<LineCategory>> CategoriesForAsync(
        SlipKind kind, IReadOnlyList<SalesOrderLine> existing, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(existing);
        var all = await db.LineCategories.AsNoTracking().Where(c => c.SlipKind == kind).OrderBy(c => c.Code).ToListAsync(ct);
        return all.Where(c => c.IsActive || existing.Any(l => l.Behavior == c.Behavior && l.CategoryName == c.Name)).ToList();
    }

    /// <summary>入力した明細を、伝票の明細の内容にする。</summary>
    /// <param name="input">入力した明細。</param>
    /// <param name="kind">伝票の種類。</param>
    /// <param name="existing">変更前の明細。同じ商品は、当時の商品名・単位・税区分を引き継ぐ（決め直す場合、税区分は除く）。</param>
    /// <param name="trade">輸出免税の取引か。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>伝票の明細の内容。</returns>
    public async Task<List<SalesOrderLineSpec>> BuildAsync(
        IReadOnlyList<SalesOrderLineInput> input, SlipKind kind, IReadOnlyList<SalesOrderLine> existing, ExportTrade trade,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(existing);

        var categories = await CategoriesForAsync(kind, existing, ct);
        var productIds = input.Select(l => l.ProductId).OfType<int>().Distinct().ToList();
        var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var extraUnits = await db.ProductUnits.AsNoTracking().Where(u => productIds.Contains(u.ProductId)).ToListAsync(ct);
        var unitIds = products.Values.Select(p => p.UnitId).Concat(extraUnits.Select(u => u.UnitId)).Distinct().ToList();
        var units = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        var seen = new Dictionary<int, int>();
        return input.Select((line, index) =>
        {
            // 区分を指定したのに、使えない区分（存在しない、ほかの伝票の区分、無効）なら、通常の明細にせずエラーにする。
            if (line.LineCategoryId is { } categoryId && categories.All(c => c.Id != categoryId))
            {
                throw new DomainException($"{index + 1}行目：選択した区分は使えません。");
            }

            var (behavior, categoryName) = CategoryOf(line, categories, kind);
            if (line.Amount is { } amount && amount != decimal.Truncate(amount))
            {
                throw new DomainException($"{index + 1}行目：金額は円単位で入力してください。");
            }

            if (!behavior.IsAdjustment() && line.Amount < 0)
            {
                throw new DomainException($"{index + 1}行目：金額は0以上で入力してください。");
            }

            if (!behavior.UsesProduct())
            {
                var name = string.IsNullOrWhiteSpace(line.ProductName) ? null : line.ProductName.Trim();
                if (name is null && behavior == LineBehavior.Misc)
                {
                    throw new DomainException($"{index + 1}行目：品名を入力してください。");
                }

                if (!TaxCategoryRules.ForSales.Contains(line.TaxCategory))
                {
                    throw new DomainException($"{index + 1}行目：税区分が正しくありません。");
                }

                return new SalesOrderLineSpec(
                    null, name ?? categoryName, string.IsNullOrWhiteSpace(line.Unit) ? "式" : line.Unit.Trim(),
                    line.Quantity ?? 0, line.UnitPrice ?? -1, line.TaxCategory, behavior, categoryName, line.Amount,
                    behavior.IsAdjustment() && DocumentNumbers.Upgrade(MasterLookupService.NormalizeCode(line.RelatedSlipNumber)) is { Length: > 0 } related
                        ? related
                        : null,
                    IsTaxInclusive: InclusiveOf(line, FreeRowBefore(existing, index + 1, behavior), line.TaxCategory));
            }

            if (line.ProductId is not { } productId)
            {
                throw new DomainException($"{index + 1}行目：商品を選択してください。");
            }

            // 同じ商品の行は、先頭から順に、既存の明細と対応させる（既存より多い行は、新しい行として扱う）。
            var nth = seen.GetValueOrDefault(productId);
            seen[productId] = nth + 1;
            var sameProduct = existing.Where(l => l.ProductId == productId).OrderBy(l => l.LineNo).ToList();
            var product = products.GetValueOrDefault(productId);
            // 販売をやめた（無効な）商品でも、返品は受け付ける。
            if (nth >= sameProduct.Count && (product is null || (!product.IsActive && behavior != LineBehavior.Return)))
            {
                throw new DomainException($"{index + 1}行目：選択した商品は使えません。");
            }

            // 既存より多い行も、受注した時点の商品名・税区分・基準単位を引き継ぐ（合計の表示と保存を一致させる）。
            var before = sameProduct.Count > nth ? sameProduct[nth] : sameProduct.FirstOrDefault();

            var baseUnit = before?.BaseUnit is { Length: > 0 } ? before.BaseUnit : units[product!.UnitId];
            var (unit, conversion) = ChooseUnit(line, index + 1, before, baseUnit, productId, extraUnits, units);
            // 決め直すなら商品の今の区分（なければ保存した区分）、決め直さないなら保存した区分（なければ商品の区分）から、取引に合わせて決める。
            var taxCategory = trade.Decide(trade.Redecide ? product?.TaxCategory ?? before!.TaxCategory : before?.TaxCategory ?? product!.TaxCategory);
            return new SalesOrderLineSpec(
                productId,
                before?.ProductName ?? product!.Name,
                unit,
                line.Quantity ?? 0,
                line.UnitPrice ?? -1,
                taxCategory,
                behavior, categoryName, line.Amount,
                ConversionQuantity: conversion, BaseUnit: baseUnit,
                IsTaxInclusive: InclusiveOf(line, before, taxCategory));
        }).ToList();
    }

    /// <summary>
    /// 商品でない行（値引き・送料・諸口・調整）の、変更前の同じ行（同じ行番号で、商品なし、同じ区分の扱い）。基準を引き継ぐために使う。
    /// </summary>
    /// <param name="existing">変更前の明細。</param>
    /// <param name="lineNo">入力の行番号。</param>
    /// <param name="behavior">入力した区分の扱い。</param>
    /// <returns>変更前の同じ行（なければ null）。</returns>
    private static SalesOrderLine? FreeRowBefore(IReadOnlyList<SalesOrderLine> existing, int lineNo, LineBehavior behavior)
        => existing.FirstOrDefault(l => l.LineNo == lineNo && l.ProductId is null && l.Behavior == behavior);

    /// <summary>
    /// 商品の行の単価の基準（税込か）。指定があればそのとおり（課税でない区分への指定は、受注・伝票の作成でエラーになる）。
    /// 指定がなければ、変更前の同じ商品の行の基準を引き継ぐ（税区分が課税でなくなった場合は税抜にする）。
    /// </summary>
    /// <param name="line">入力した明細。</param>
    /// <param name="before">同じ商品の変更前の明細。</param>
    /// <param name="taxCategory">決めた税区分。</param>
    /// <returns>単価が税込なら true。</returns>
    private static bool InclusiveOf(SalesOrderLineInput line, SalesOrderLine? before, TaxCategory taxCategory)
        => line.IsTaxInclusive ?? (before?.IsTaxInclusive == true && taxCategory.IsTaxable());

    /// <summary>
    /// 商品の行の単位と換算数量。単位の指定がなければ基準単位。
    /// 基準単位の換算数量は1。ほかの単位は、入力した換算数量（空ならマスタの値）。
    /// </summary>
    /// <param name="line">入力した明細。</param>
    /// <param name="lineNo">行番号（エラーメッセージ用）。</param>
    /// <param name="before">同じ商品の変更前の明細。</param>
    /// <param name="baseUnit">基準単位。</param>
    /// <param name="productId">商品の Id。</param>
    /// <param name="extraUnits">商品の追加の単位。</param>
    /// <param name="units">単位の Id と名称。</param>
    /// <returns>単位と換算数量。</returns>
    private static (string Unit, decimal Conversion) ChooseUnit(
        SalesOrderLineInput line, int lineNo, SalesOrderLine? before, string baseUnit, int productId,
        IReadOnlyList<ProductUnit> extraUnits, Dictionary<int, string> units)
    {
        var chosen = string.IsNullOrWhiteSpace(line.ProductUnit) ? null : line.ProductUnit.Trim();
        if (chosen is null || chosen == baseUnit)
        {
            if (line.ConversionQuantity is { } given && given != 1)
            {
                throw new DomainException($"{lineNo}行目：基準単位の換算数量は1です。");
            }

            return (baseUnit, 1);
        }

        var master = extraUnits.FirstOrDefault(u => u.ProductId == productId && units[u.UnitId] == chosen);
        if (master is null)
        {
            // 変更前の明細と同じ単位なら、マスタから外れていても引き継ぐ。
            if (before is not null && before.Unit == chosen)
            {
                return (chosen, line.ConversionQuantity ?? before.ConversionQuantity);
            }

            throw new DomainException($"{lineNo}行目：単位「{chosen}」は、この商品に登録されていません。");
        }

        return (chosen, line.ConversionQuantity ?? master.ConversionQuantity);
    }

    /// <summary>入力中の消費税調整の行の額（税区分ごと）。</summary>
    /// <param name="input">入力中の明細。</param>
    /// <param name="kind">伝票の種類。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>税区分ごとの調整額。</returns>
    public async Task<IReadOnlyDictionary<TaxCategory, decimal>> TaxDeltasAsync(
        IReadOnlyList<SalesOrderLineInput> input, SlipKind kind, CancellationToken ct = default)
    {
        var categories = await CategoriesAsync(kind, ct);
        return input
            .Where(l => l.Amount is >= -999999999 and <= 999999999
                && CategoryOf(l, categories, kind).Behavior == LineBehavior.TaxAdjust)
            .GroupBy(l => l.TaxCategory)
            .ToDictionary(g => g.Key, g => g.Sum(l => decimal.Truncate(l.Amount!.Value)));
    }

    /// <summary>入力中の明細の金額と税率（合計のプレビュー用）。入力が済んでいない行は無視する。</summary>
    /// <param name="input">入力中の明細。</param>
    /// <param name="kind">伝票の種類。</param>
    /// <param name="existing">変更前の明細。</param>
    /// <param name="rounding">金額の端数処理。</param>
    /// <param name="date">税率を決める日付。</param>
    /// <param name="trade">輸出免税の取引か。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>税計算の対象の明細。</returns>
    public async Task<IReadOnlyList<TaxableLine>> PreviewAsync(
        IReadOnlyList<SalesOrderLineInput> input, SlipKind kind, IReadOnlyList<SalesOrderLine> existing,
        RoundingMode rounding, DateOnly date, ExportTrade trade, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(existing);

        var categories = await CategoriesForAsync(kind, existing, ct);
        // 同じ商品の行は、先頭から順に、既存の明細と対応させる。番号は、入力が済んでいない行も含めて数える（BuildAsync と同じ）。
        var counted = new Dictionary<int, int>();
        var complete = input
            .Select((l, index) =>
            {
                var behavior = CategoryOf(l, categories, kind).Behavior;
                var nth = 0;
                if (behavior.UsesProduct() && l.ProductId is { } id)
                {
                    nth = counted.GetValueOrDefault(id);
                    counted[id] = nth + 1;
                }

                return (Line: l, Behavior: behavior, Index: index, Nth: nth);
            })
            .Where(x => x.Line is { Quantity: > 0 and <= 999999, UnitPrice: >= 0 and <= 999999999 }
                && (x.Behavior.IsAdjustment()
                    ? x.Line.Amount is >= -999999999 and <= 999999999
                    : x.Line.Amount is null or (>= 0 and <= 999999999))
                && (x.Line.ProductId is not null || !x.Behavior.UsesProduct()))
            .ToList();
        var productIds = complete.Select(x => x.Line.ProductId).OfType<int>().ToList();
        var taxes = await db.Products.AsNoTracking()
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.TaxCategory, ct);
        // BuildAsync と同じ規則：決め直さないなら、保存した受注の区分を使う。
        if (!trade.Redecide)
        {
            foreach (var line in existing.Where(l => l.ProductId is not null))
            {
                taxes[line.ProductId!.Value] = line.TaxCategory;
            }
        }

        return complete
            .Where(x => !x.Behavior.UsesProduct() || taxes.ContainsKey(x.Line.ProductId!.Value))
            .Select(x =>
            {
                var category = x.Behavior.UsesProduct() ? trade.Decide(taxes[x.Line.ProductId!.Value]) : x.Line.TaxCategory;
                SalesOrderLine? before;
                if (x.Behavior.UsesProduct())
                {
                    var sameProduct = existing.Where(l => l.ProductId == x.Line.ProductId).OrderBy(l => l.LineNo).ToList();
                    before = sameProduct.Count > x.Nth ? sameProduct[x.Nth] : sameProduct.FirstOrDefault();
                }
                else
                {
                    before = FreeRowBefore(existing, x.Index + 1, x.Behavior);
                }

                return new TaxableLine(
                    x.Behavior == LineBehavior.TaxAdjust
                        ? 0
                        : SalesOrderLine.AmountOf(x.Line.Quantity!.Value, x.Line.UnitPrice!.Value, rounding, x.Behavior, x.Line.Amount),
                    TaxRateTable.Get(category, date),
                    x.Behavior != LineBehavior.TaxAdjust && InclusiveOf(x.Line, before, category));
            })
            .ToList();
    }

    /// <summary>区分の指定がなければ通常の明細。</summary>
    /// <param name="line">入力した明細。</param>
    /// <param name="categories">選べる区分。</param>
    /// <param name="kind">伝票の種類。</param>
    /// <returns>区分の扱いと名称。</returns>
    private static (LineBehavior Behavior, string Name) CategoryOf(
        SalesOrderLineInput line, IReadOnlyList<LineCategory> categories, SlipKind kind)
        => categories.FirstOrDefault(c => c.Id == line.LineCategoryId) is { } category
            ? (category.Behavior, category.Name)
            : (LineBehavior.Normal, kind == SlipKind.Sales ? "売上" : "受注");
}
