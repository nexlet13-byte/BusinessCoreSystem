package jp.businesscore.attendance.request;

import java.util.List;
import jp.businesscore.attendance.employee.Employee;
import org.springframework.stereotype.Component;

/** 固定の承認ルート。どの申請も「直属の上長」の1段だけ（上長がいなければ管理者）。設定による切り替えは J3b。 */
@Component
public class FixedRouteProvider implements RouteProvider {

    @Override
    public List<RouteStep> route(Employee applicant, RequestType type) {
        return List.of(RouteStep.of(StepResolver.MANAGER));
    }
}
