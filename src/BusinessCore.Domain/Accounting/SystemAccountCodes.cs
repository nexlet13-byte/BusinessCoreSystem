namespace BusinessCore.Domain.Accounting;

/// <summary>仕訳の自動生成で使う勘定科目コード。</summary>
public static class SystemAccountCodes
{
    public const string Cash = "1110";
    public const string OrdinaryDeposit = "1130";
    public const string AccountsReceivable = "1210";
    public const string ElectronicallyRecordedReceivables = "1220";
    public const string NotesReceivable = "1230";
    public const string AllowanceForDoubtfulAccounts = "1290";
    public const string Merchandise = "1310";
    public const string ProvisionalTaxPaid = "1410";
    public const string AccountsPayable = "2110";
    public const string ProvisionalTaxReceived = "2210";
    public const string Sales = "4110";
    public const string CostOfSales = "5110";
    public const string Purchases = "5120";
    public const string BankCharges = "5410";
    public const string SalesCashDiscount = "5420";
    public const string MiscellaneousLoss = "5990";
    public const string MiscellaneousIncome = "4910";
    public const string AdvancesReceived = "2230";
    public const string RetainedEarnings = "3120";
}
