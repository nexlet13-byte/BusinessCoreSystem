package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.mockito.Mockito.mock;

import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.request.FixedRouteProvider;
import jp.businesscore.attendance.request.RequestType;
import jp.businesscore.attendance.request.RouteStep;
import jp.businesscore.attendance.request.StepResolver;
import org.junit.jupiter.api.Test;

/** 固定の承認ルート（本番で使うもの）が、直属の上長の1段であることを確かめる（他の試験は差し替えたルートを使うため）。 */
class FixedRouteProviderTest {

    /** 打刻の修正は、直属の上長の1段だけ。 */
    @Test
    void punchCorrectionIsOneStepByManager() {
        assertThat(new FixedRouteProvider().route(mock(Employee.class), RequestType.PUNCH_CORRECTION))
                .containsExactly(RouteStep.of(StepResolver.MANAGER));
    }
}
