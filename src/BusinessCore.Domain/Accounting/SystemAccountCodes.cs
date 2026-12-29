namespace BusinessCore.Domain.Accounting;

/// <summary>仕訳の自動生成で使う勘定科目コード。</summary>
public static class SystemAccountCodes
{
    /// <summary>現金。</summary>
    public const string Cash = "1110";
    /// <summary>当座預金。</summary>
    public const string CurrentDeposit = "1120";
    /// <summary>普通預金。</summary>
    public const string OrdinaryDeposit = "1130";
    /// <summary>売掛金。</summary>
    public const string AccountsReceivable = "1210";
    /// <summary>電子記録債権。</summary>
    public const string ElectronicallyRecordedReceivables = "1220";
    /// <summary>受取手形。</summary>
    public const string NotesReceivable = "1230";
    /// <summary>貸倒引当金。</summary>
    public const string AllowanceForDoubtfulAccounts = "1290";
    /// <summary>貸倒引当金戻入（引当金が多すぎたときの収益）。</summary>
    public const string AllowanceReversal = "4920";
    /// <summary>貸倒引当金繰入（引当金を増やしたときの費用）。</summary>
    public const string ProvisionForDoubtfulAccounts = "5310";
    /// <summary>商品。</summary>
    public const string Merchandise = "1310";
    /// <summary>仮払消費税。</summary>
    public const string ProvisionalTaxPaid = "1410";
    /// <summary>買掛金。</summary>
    public const string AccountsPayable = "2110";
    /// <summary>仮受消費税。</summary>
    public const string ProvisionalTaxReceived = "2210";
    /// <summary>売上。</summary>
    public const string Sales = "4110";
    /// <summary>売上原価。</summary>
    public const string CostOfSales = "5110";
    /// <summary>仕入。</summary>
    public const string Purchases = "5120";
    /// <summary>仕入価格差異（入荷の暫定の単価と請求書の単価の差）。</summary>
    public const string PurchasePriceVariance = "5130";
    /// <summary>見本品費（サンプルとして出した在庫）。</summary>
    public const string SampleExpense = "5350";
    /// <summary>貸倒損失（貸倒引当金で足りない貸倒れ）。</summary>
    public const string BadDebtLoss = "5320";
    /// <summary>支払手数料（振込手数料）。</summary>
    public const string BankCharges = "5410";
    /// <summary>売上割引。</summary>
    public const string SalesCashDiscount = "5420";
    /// <summary>雑損失。</summary>
    public const string MiscellaneousLoss = "5990";
    /// <summary>雑収入。</summary>
    public const string MiscellaneousIncome = "4910";
    /// <summary>前受金。</summary>
    public const string AdvancesReceived = "2230";
    /// <summary>預り金（源泉所得税）。</summary>
    public const string WithholdingTaxPayable = "2310";
    /// <summary>預り金（住民税）。</summary>
    public const string ResidentTaxPayable = "2320";
    /// <summary>預り金（社会保険料。本人負担分と会社負担分）。</summary>
    public const string SocialInsurancePayable = "2330";
    /// <summary>預り金（雇用保険料。本人負担分）。</summary>
    public const string EmploymentInsurancePayable = "2340";
    /// <summary>未払費用（労働保険料。会社負担分）。</summary>
    public const string AccruedLaborInsurance = "2350";
    /// <summary>給料手当。</summary>
    public const string SalaryExpense = "5510";
    /// <summary>法定福利費。</summary>
    public const string StatutoryWelfare = "5520";
    /// <summary>開始残高（前のシステムから引き継ぐ残高の相手科目）。</summary>
    public const string OpeningBalance = "3900";
    /// <summary>繰越利益剰余金。</summary>
    public const string RetainedEarnings = "3120";
}
