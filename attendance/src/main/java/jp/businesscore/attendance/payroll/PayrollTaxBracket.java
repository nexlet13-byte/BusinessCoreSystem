package jp.businesscore.attendance.payroll;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.Id;
import jakarta.persistence.Table;

/** 源泉所得税のサンプルの区間表の1行（下限以上の課税対象額に、税額を引く）。 */
@Entity
@Table(name = "payroll_tax_brackets")
public class PayrollTaxBracket {

    /** 下限（円）。 */
    @Id
    @Column(name = "lower_bound", nullable = false)
    private int lowerBound;

    /** 税額（円）。 */
    @Column(name = "tax", nullable = false)
    private int tax;

    /** JPA が使う引数なしのコンストラクタ。 */
    protected PayrollTaxBracket() {
    }

    /**
     * 区間を作る。
     *
     * @param lowerBound 下限（円）
     * @param tax        税額（円）
     */
    public PayrollTaxBracket(int lowerBound, int tax) {
        this.lowerBound = lowerBound;
        this.tax = tax;
    }

    /**
     * 下限（円） を返す。
     *
     * @return 値
     */
    public int getLowerBound() {
        return lowerBound;
    }

    /**
     * 税額（円） を返す。
     *
     * @return 値
     */
    public int getTax() {
        return tax;
    }
}
