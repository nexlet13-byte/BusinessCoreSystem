package jp.businesscore.attendance.request;

import java.util.List;
import jp.businesscore.attendance.employee.Employee;

/** 既定の承認ルート。どの申請も「直属の上長」の1段だけ（上長がいなければ管理者）。部署・社員の設定がないときに使う。 */
public class FixedRouteProvider implements RouteProvider {

    @Override
    public List<RouteStep> route(Employee applicant, RequestType type) {
        return List.of(RouteStep.of(StepResolver.MANAGER));
    }
}
