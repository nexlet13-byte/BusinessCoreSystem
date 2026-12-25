package jp.businesscore.attendance.master;

import java.util.ArrayList;
import java.util.List;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.request.RouteStep;
import jp.businesscore.attendance.request.StepResolver;

/**
 * 承認ルートの入力フォーム。段の欄は {@link #SLOTS} 個あり、決め方が空の欄は使わない。
 */
public class RouteForm {

    /** 画面に出す段の欄の数（ルートの段数の上限と同じ）。 */
    public static final int SLOTS = 5;

    /** 画面を開いたときの、部署または社員の版。 */
    private long version;

    /** 欄ごとの承認者の決め方（使わない欄は null）。 */
    private List<StepResolver> resolver = new ArrayList<>();

    /** 欄ごとの、指定した社員の主キー。 */
    private List<Long> employeeId = new ArrayList<>();

    /**
     * 保存済みの段の並びから、フォームを作る。
     *
     * @param version 版
     * @param steps   段の並び（なければ空）
     * @return フォーム
     */
    public static RouteForm of(long version, List<RouteStep> steps) {
        RouteForm f = new RouteForm();
        f.version = version;
        for (int i = 0; i < SLOTS; i++) {
            f.resolver.add(i < steps.size() ? steps.get(i).resolver() : null);
            f.employeeId.add(i < steps.size() ? steps.get(i).employeeId() : null);
        }
        return f;
    }

    /**
     * 入力された欄から、段の並びを作る（決め方が空の欄は飛ばして、詰める）。
     *
     * @return 段の並び
     */
    public List<RouteStep> toSteps() {
        List<RouteStep> steps = new ArrayList<>();
        for (int i = 0; i < resolver.size(); i++) {
            Long id = i < employeeId.size() ? employeeId.get(i) : null;
            if (resolver.get(i) != null) {
                steps.add(new RouteStep(resolver.get(i), id));
            } else if (id != null) {
                throw new BusinessRuleException((i + 1) + "次の承認者の決め方を選んでください。");
            }
        }
        return steps;
    }

    /**
     * 版を返す。
     *
     * @return 版
     */
    public long getVersion() {
        return version;
    }

    /**
     * 版を設定する。
     *
     * @param version 版
     */
    public void setVersion(long version) {
        this.version = version;
    }

    /**
     * 欄ごとの決め方を返す。
     *
     * @return 決め方の一覧
     */
    public List<StepResolver> getResolver() {
        return resolver;
    }

    /**
     * 欄ごとの決め方を設定する。
     *
     * @param resolver 決め方の一覧
     */
    public void setResolver(List<StepResolver> resolver) {
        this.resolver = resolver;
    }

    /**
     * 欄ごとの指定した社員を返す。
     *
     * @return 社員の主キーの一覧
     */
    public List<Long> getEmployeeId() {
        return employeeId;
    }

    /**
     * 欄ごとの指定した社員を設定する。
     *
     * @param employeeId 社員の主キーの一覧
     */
    public void setEmployeeId(List<Long> employeeId) {
        this.employeeId = employeeId;
    }
}
