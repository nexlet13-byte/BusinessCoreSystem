package jp.businesscore.attendance;

import java.util.List;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.request.RequestType;
import jp.businesscore.attendance.request.RouteProvider;
import jp.businesscore.attendance.request.RouteStep;
import jp.businesscore.attendance.request.StepResolver;
import org.springframework.boot.test.context.TestConfiguration;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Primary;

/** テスト用の、承認ルートを切り替えられる {@link RouteProvider}。1段・2段・3段のルートを試すのに使う。 */
public class TestRoutes implements RouteProvider {

    /** 既定のルート（直属の上長の1段）。 */
    static final List<RouteStep> DEFAULT = List.of(RouteStep.of(StepResolver.MANAGER));

    /** いまのルート。 */
    private volatile List<RouteStep> route = DEFAULT;

    /**
     * ルートを切り替える。
     *
     * @param steps 段の並び
     */
    public void set(RouteStep... steps) {
        this.route = List.of(steps);
    }

    /** 既定のルートに戻す。 */
    public void reset() {
        this.route = DEFAULT;
    }

    @Override
    public List<RouteStep> route(Employee applicant, RequestType type) {
        return route;
    }

    /** 本物のルートの代わりに、これを使う設定。 */
    @TestConfiguration(proxyBeanMethods = false)
    public static class Config {

        /**
         * 切り替えられるルート。
         *
         * @return ルート
         */
        @Bean
        @Primary
        TestRoutes testRoutes() {
            return new TestRoutes();
        }
    }
}
