package jp.businesscore.attendance.payroll;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.Id;
import jakarta.persistence.IdClass;
import jakarta.persistence.Table;
import jakarta.persistence.Version;
import java.math.BigDecimal;

/** 社員ごとの給与の結果（計算した時点の数字をそのまま保存する）。 */
@Entity
@Table(name = "payroll_slips")
@IdClass(PayrollSlip.Key.class)
public class PayrollSlip {

    /** 給与計算の主キー。 */
    @Id
    @Column(name = "run_id", nullable = false)
    private Long runId;

    /** 社員の主キー。 */
    @Id
    @Column(name = "employee_id", nullable = false)
    private Long employeeId;

    /** 版（新規の行かを、保存のときに読み直さずに判定するためのもの。明細は書き換えない）。 */
    @Version
    @Column(name = "row_version", nullable = false)
    private Long rowVersion;

    /** 社員番号（締めた時点のもの）。 */
    @Column(name = "employee_no", nullable = false)
    private String employeeNo;

    /** 氏名（締めた時点のもの）。 */
    @Column(name = "employee_name", nullable = false)
    private String employeeName;

    /** 基本給。 */
    @Column(name = "base_salary", nullable = false)
    private int baseSalary;

    /** 固定手当。 */
    @Column(name = "fixed_allowance", nullable = false)
    private int fixedAllowance;

    /** 通勤手当。 */
    @Column(name = "commute_allowance", nullable = false)
    private int commuteAllowance;

    /** 時間単価（円。表示用に小数第2位まで）。 */
    @Column(name = "hourly_rate", nullable = false)
    private BigDecimal hourlyRate;

    /** 法定内残業（分）。 */
    @Column(name = "legal_overtime_min", nullable = false)
    private int legalOvertimeMin;

    /** 時間外・60時間以内（分）。 */
    @Column(name = "overtime_min", nullable = false)
    private int overtimeMin;

    /** 時間外・60時間超（分）。 */
    @Column(name = "over60_min", nullable = false)
    private int over60Min;

    /** 休日労働（分）。 */
    @Column(name = "holiday_min", nullable = false)
    private int holidayMin;

    /** 深夜（分）。 */
    @Column(name = "night_min", nullable = false)
    private int nightMin;

    /** 遅刻と早退の合計（分）。 */
    @Column(name = "late_early_min", nullable = false)
    private int lateEarlyMin;

    /** 週40時間超で時間外に移った、所定内の分（分）。 */
    @Column(name = "shifted_scheduled_min", nullable = false)
    private int shiftedScheduledMin;

    /** その月の所定労働日数。 */
    @Column(name = "scheduled_days", nullable = false)
    private int scheduledDays;

    /** 欠勤の日数。 */
    @Column(name = "absence_days", nullable = false)
    private BigDecimal absenceDays;

    /** 無給として控除した代休の日数（有給の設定なら 0）。 */
    @Column(name = "compensatory_days", nullable = false)
    private BigDecimal compensatoryDays;

    /** 法定内残業の手当。 */
    @Column(name = "legal_overtime_pay", nullable = false)
    private int legalOvertimePay;

    /** 時間外の手当（60時間以内）。 */
    @Column(name = "overtime_pay", nullable = false)
    private int overtimePay;

    /** 時間外の手当（60時間超）。 */
    @Column(name = "over60_pay", nullable = false)
    private int over60Pay;

    /** 休日労働の手当。 */
    @Column(name = "holiday_pay", nullable = false)
    private int holidayPay;

    /** 深夜の加算。 */
    @Column(name = "night_pay", nullable = false)
    private int nightPay;

    /** 欠勤・無給の代休の控除。 */
    @Column(name = "absence_deduction", nullable = false)
    private int absenceDeduction;

    /** 遅刻・早退の控除。 */
    @Column(name = "late_early_deduction", nullable = false)
    private int lateEarlyDeduction;

    /** 時間外に移った所定内の分の差引（月給に含まれる分）。 */
    @Column(name = "shifted_offset", nullable = false)
    private int shiftedOffset;

    /** 総支給額。 */
    @Column(name = "gross_pay", nullable = false)
    private int grossPay;

    /** 健康保険（本人）。 */
    @Column(name = "health_employee", nullable = false)
    private int healthEmployee;

    /** 厚生年金（本人）。 */
    @Column(name = "pension_employee", nullable = false)
    private int pensionEmployee;

    /** 雇用保険（本人）。 */
    @Column(name = "employment_employee", nullable = false)
    private int employmentEmployee;

    /** 源泉所得税の課税対象額。 */
    @Column(name = "taxable_amount", nullable = false)
    private int taxableAmount;

    /** 源泉所得税。 */
    @Column(name = "withholding_tax", nullable = false)
    private int withholdingTax;

    /** 住民税。 */
    @Column(name = "resident_tax", nullable = false)
    private int residentTax;

    /** 差引支給額。 */
    @Column(name = "net_pay", nullable = false)
    private int netPay;

    /** 健康保険（会社）。 */
    @Column(name = "health_employer", nullable = false)
    private int healthEmployer;

    /** 厚生年金（会社）。 */
    @Column(name = "pension_employer", nullable = false)
    private int pensionEmployer;

    /** 雇用保険（会社）。 */
    @Column(name = "employment_employer", nullable = false)
    private int employmentEmployer;

    /** 労災保険（会社）。 */
    @Column(name = "workers_comp_employer", nullable = false)
    private int workersCompEmployer;

    /** JPA が使う引数なしのコンストラクタ。 */
    protected PayrollSlip() {
    }

    /**
     * 複合主キー。
     *
     * @param runId      給与計算の主キー
     * @param employeeId 社員の主キー
     */
    public record Key(Long runId, Long employeeId) implements java.io.Serializable {
    }

    /**
     * 計算の入力と結果から、社員の結果の行を作る。
     *
     * @param runId      給与計算の主キー
     * @param employeeId 社員の主キー
     * @param no         社員番号
     * @param name       氏名
     * @param in         入力
     * @param r          結果
     * @return 行
     */
    static PayrollSlip of(Long runId, Long employeeId, String no, String name, PayrollInput in, PayrollResult r) {
        PayrollSlip s = new PayrollSlip();
        s.runId = runId;
        s.employeeId = employeeId;
        s.employeeNo = no;
        s.employeeName = name;
        s.baseSalary = in.baseSalary();
        s.fixedAllowance = in.fixedAllowance();
        s.commuteAllowance = in.commuteAllowance();
        s.hourlyRate = r.hourlyRate();
        s.legalOvertimeMin = in.legalOvertimeMin();
        s.overtimeMin = in.overtimeMin();
        s.over60Min = in.over60Min();
        s.holidayMin = in.holidayMin();
        s.nightMin = in.nightMin();
        s.lateEarlyMin = in.lateEarlyMin();
        s.shiftedScheduledMin = in.shiftedScheduledMin();
        s.scheduledDays = in.scheduledDays();
        s.absenceDays = in.absenceDays();
        s.compensatoryDays = in.unpaidCompensatoryDays();
        s.legalOvertimePay = r.legalOvertimePay();
        s.overtimePay = r.overtimePay();
        s.over60Pay = r.over60Pay();
        s.holidayPay = r.holidayPay();
        s.nightPay = r.nightPay();
        s.absenceDeduction = r.absenceDeduction();
        s.lateEarlyDeduction = r.lateEarlyDeduction();
        s.shiftedOffset = r.shiftedOffset();
        s.grossPay = r.grossPay();
        s.healthEmployee = r.healthEmployee();
        s.pensionEmployee = r.pensionEmployee();
        s.employmentEmployee = r.employmentEmployee();
        s.taxableAmount = r.taxableAmount();
        s.withholdingTax = r.withholdingTax();
        s.residentTax = r.residentTax();
        s.netPay = r.netPay();
        s.healthEmployer = r.healthEmployer();
        s.pensionEmployer = r.pensionEmployer();
        s.employmentEmployer = r.employmentEmployer();
        s.workersCompEmployer = r.workersCompEmployer();
        return s;
    }

    /**
     * 給与計算の主キー を返す。
     *
     * @return 値
     */
    public Long getRunId() {
        return runId;
    }

    /**
     * 社員の主キー を返す。
     *
     * @return 値
     */
    public Long getEmployeeId() {
        return employeeId;
    }

    /**
     * 社員番号（締めた時点のもの） を返す。
     *
     * @return 値
     */
    public String getEmployeeNo() {
        return employeeNo;
    }

    /**
     * 氏名（締めた時点のもの） を返す。
     *
     * @return 値
     */
    public String getEmployeeName() {
        return employeeName;
    }

    /**
     * 基本給 を返す。
     *
     * @return 値
     */
    public int getBaseSalary() {
        return baseSalary;
    }

    /**
     * 固定手当 を返す。
     *
     * @return 値
     */
    public int getFixedAllowance() {
        return fixedAllowance;
    }

    /**
     * 通勤手当 を返す。
     *
     * @return 値
     */
    public int getCommuteAllowance() {
        return commuteAllowance;
    }

    /**
     * 時間単価（円。表示用に小数第2位まで） を返す。
     *
     * @return 値
     */
    public BigDecimal getHourlyRate() {
        return hourlyRate;
    }

    /**
     * 法定内残業（分） を返す。
     *
     * @return 値
     */
    public int getLegalOvertimeMin() {
        return legalOvertimeMin;
    }

    /**
     * 時間外・60時間以内（分） を返す。
     *
     * @return 値
     */
    public int getOvertimeMin() {
        return overtimeMin;
    }

    /**
     * 時間外・60時間超（分） を返す。
     *
     * @return 値
     */
    public int getOver60Min() {
        return over60Min;
    }

    /**
     * 休日労働（分） を返す。
     *
     * @return 値
     */
    public int getHolidayMin() {
        return holidayMin;
    }

    /**
     * 深夜（分） を返す。
     *
     * @return 値
     */
    public int getNightMin() {
        return nightMin;
    }

    /**
     * 遅刻と早退の合計（分） を返す。
     *
     * @return 値
     */
    public int getLateEarlyMin() {
        return lateEarlyMin;
    }

    /**
     * 週40時間超で時間外に移った、所定内の分 を返す。
     *
     * @return 値
     */
    public int getShiftedScheduledMin() {
        return shiftedScheduledMin;
    }

    /**
     * 時間外に移った所定内の分の差引 を返す。
     *
     * @return 値
     */
    public int getShiftedOffset() {
        return shiftedOffset;
    }

    /**
     * その月の所定労働日数 を返す。
     *
     * @return 値
     */
    public int getScheduledDays() {
        return scheduledDays;
    }

    /**
     * 欠勤の日数 を返す。
     *
     * @return 値
     */
    public BigDecimal getAbsenceDays() {
        return absenceDays;
    }

    /**
     * 無給として控除した代休の日数（有給の設定なら 0） を返す。
     *
     * @return 値
     */
    public BigDecimal getCompensatoryDays() {
        return compensatoryDays;
    }

    /**
     * 法定内残業の手当 を返す。
     *
     * @return 値
     */
    public int getLegalOvertimePay() {
        return legalOvertimePay;
    }

    /**
     * 時間外の手当（60時間以内） を返す。
     *
     * @return 値
     */
    public int getOvertimePay() {
        return overtimePay;
    }

    /**
     * 時間外の手当（60時間超） を返す。
     *
     * @return 値
     */
    public int getOver60Pay() {
        return over60Pay;
    }

    /**
     * 休日労働の手当 を返す。
     *
     * @return 値
     */
    public int getHolidayPay() {
        return holidayPay;
    }

    /**
     * 深夜の加算 を返す。
     *
     * @return 値
     */
    public int getNightPay() {
        return nightPay;
    }

    /**
     * 欠勤・無給の代休の控除 を返す。
     *
     * @return 値
     */
    public int getAbsenceDeduction() {
        return absenceDeduction;
    }

    /**
     * 遅刻・早退の控除 を返す。
     *
     * @return 値
     */
    public int getLateEarlyDeduction() {
        return lateEarlyDeduction;
    }

    /**
     * 総支給額 を返す。
     *
     * @return 値
     */
    public int getGrossPay() {
        return grossPay;
    }

    /**
     * 健康保険（本人） を返す。
     *
     * @return 値
     */
    public int getHealthEmployee() {
        return healthEmployee;
    }

    /**
     * 厚生年金（本人） を返す。
     *
     * @return 値
     */
    public int getPensionEmployee() {
        return pensionEmployee;
    }

    /**
     * 雇用保険（本人） を返す。
     *
     * @return 値
     */
    public int getEmploymentEmployee() {
        return employmentEmployee;
    }

    /**
     * 源泉所得税の課税対象額 を返す。
     *
     * @return 値
     */
    public int getTaxableAmount() {
        return taxableAmount;
    }

    /**
     * 源泉所得税 を返す。
     *
     * @return 値
     */
    public int getWithholdingTax() {
        return withholdingTax;
    }

    /**
     * 住民税 を返す。
     *
     * @return 値
     */
    public int getResidentTax() {
        return residentTax;
    }

    /**
     * 差引支給額 を返す。
     *
     * @return 値
     */
    public int getNetPay() {
        return netPay;
    }

    /**
     * 健康保険（会社） を返す。
     *
     * @return 値
     */
    public int getHealthEmployer() {
        return healthEmployer;
    }

    /**
     * 厚生年金（会社） を返す。
     *
     * @return 値
     */
    public int getPensionEmployer() {
        return pensionEmployer;
    }

    /**
     * 雇用保険（会社） を返す。
     *
     * @return 値
     */
    public int getEmploymentEmployer() {
        return employmentEmployer;
    }

    /**
     * 労災保険（会社） を返す。
     *
     * @return 値
     */
    public int getWorkersCompEmployer() {
        return workersCompEmployer;
    }
}
