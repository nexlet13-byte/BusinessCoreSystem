package jp.businesscore.attendance.request;

/**
 * 承認ルートの1段の定義（申請を出すときに、申請に写して保存する）。
 *
 * @param resolver 承認者の決め方
 * @param employeeId 指定した社員の主キー（{@link StepResolver#EMPLOYEE} のときだけ。ほかは null）
 */
public record RouteStep(StepResolver resolver, Long employeeId) {

    /**
     * 社員の指定がない段を作る。
     *
     * @param resolver 承認者の決め方（{@link StepResolver#EMPLOYEE} 以外）
     * @return 段
     */
    public static RouteStep of(StepResolver resolver) {
        return new RouteStep(resolver, null);
    }
}
