package jp.businesscore.attendance.payroll;

import java.time.LocalDate;

/**
 * 社員の給与明細の一覧の1行（確定した月の分）。
 *
 * @param month       対象月の初日
 * @param paymentDate 支給日
 * @param grossPay    総支給額
 * @param netPay      差引支給額
 */
public record PayslipSummary(LocalDate month, LocalDate paymentDate, int grossPay, int netPay) {
}
