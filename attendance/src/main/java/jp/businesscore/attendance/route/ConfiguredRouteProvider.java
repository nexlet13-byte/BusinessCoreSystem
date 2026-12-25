package jp.businesscore.attendance.route;

import java.util.List;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.request.RequestType;
import jp.businesscore.attendance.request.RouteProvider;
import jp.businesscore.attendance.request.RouteStep;
import org.springframework.stereotype.Component;

/** 設定（社員ごとの例外 → 部署 → 既定）から承認ルートを返す、本番の {@link RouteProvider}。 */
@Component
public class ConfiguredRouteProvider implements RouteProvider {

    /** ルートの設定。 */
    private final RouteService routes;

    /**
     * 作る。
     *
     * @param routes ルートの設定
     */
    public ConfiguredRouteProvider(RouteService routes) {
        this.routes = routes;
    }

    @Override
    public List<RouteStep> route(Employee applicant, RequestType type) {
        return routes.resolve(applicant, type).steps();
    }
}
