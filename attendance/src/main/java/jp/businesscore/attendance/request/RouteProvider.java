package jp.businesscore.attendance.request;

import java.util.List;
import jp.businesscore.attendance.employee.Employee;

/**
 * 申請の種類と申請者から、承認ルート（段の並び）を返す。
 *
 * <p>J3a は固定のルート（{@link FixedRouteProvider}）。J3b で、部署・社員ごとの設定から返す実装に差し替える。
 */
public interface RouteProvider {

    /**
     * 承認ルートを返す。
     *
     * @param applicant 申請者
     * @param type      申請の種類
     * @return 段の並び（1段以上。先頭が1次承認）
     */
    List<RouteStep> route(Employee applicant, RequestType type);
}
