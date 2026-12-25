package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.time.DayOfWeek;
import java.time.Duration;
import java.time.LocalTime;
import java.util.Set;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternService;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;

/** 勤務区分の登録・更新の規則（時刻の前後、休憩、名前の重複、同時編集）を確かめる。 */
@SpringBootTest
@Import(PostgresTestConfig.class)
class WorkPatternServiceTest {

    /** 勤務区分のサービス。 */
    @Autowired
    private WorkPatternService service;

    /**
     * 規則に合う勤務区分を登録する。
     *
     * @param name 名前
     * @return 登録した勤務区分（8:30〜17:30、休憩60分、日曜休み）
     */
    private WorkPattern create(String name) {
        return service.create(name, LocalTime.of(8, 30), LocalTime.of(17, 30), 60,
                Set.of(DayOfWeek.SUNDAY), DayOfWeek.SUNDAY);
    }

    /** 登録でき、所定労働時間（終業−始業−休憩）が求まる。曜日は日本語で表示できる。 */
    @Test
    void createsPattern() {
        WorkPattern p = service.create(TestSupport.uniqueName("早番"), LocalTime.of(8, 30), LocalTime.of(17, 30), 60,
                Set.of(DayOfWeek.SATURDAY, DayOfWeek.SUNDAY), DayOfWeek.SUNDAY);

        assertThat(p.scheduledWorkDuration()).isEqualTo(Duration.ofHours(8));
        assertThat(p.getScheduledOffDays()).containsExactlyInAnyOrder(DayOfWeek.SATURDAY, DayOfWeek.SUNDAY);
        assertThat(p.getScheduledOffDaysLabel()).isEqualTo("土曜日、日曜日");
        assertThat(p.getLegalHolidayDayLabel()).isEqualTo("日曜日");
        assertThat(p.isActive()).isTrue();
    }

    /** 所定休日がなくてもよい（空の集合も null も）。 */
    @Test
    void allowsNoScheduledOffDays() {
        WorkPattern none = service.create(TestSupport.uniqueName("無休"), LocalTime.of(9, 0), LocalTime.of(18, 0), 60,
                null, DayOfWeek.SUNDAY);
        assertThat(none.getScheduledOffDays()).isEmpty();
        assertThat(none.getScheduledOffDaysLabel()).isEqualTo("なし");
    }

    /** 終業が始業より後でないと登録できない（同時刻も不可）。 */
    @Test
    void requiresEndAfterStart() {
        assertThatThrownBy(() -> service.create(TestSupport.uniqueName("逆"), LocalTime.of(18, 0), LocalTime.of(9, 0),
                60, Set.of(), DayOfWeek.SUNDAY)).isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.create(TestSupport.uniqueName("同"), LocalTime.of(9, 0), LocalTime.of(9, 0),
                0, Set.of(), DayOfWeek.SUNDAY)).isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.create(TestSupport.uniqueName("空"), null, LocalTime.of(9, 0),
                0, Set.of(), DayOfWeek.SUNDAY)).isInstanceOf(BusinessRuleException.class);
    }

    /** 休憩は0分以上で、始業から終業までより短い（ちょうど同じは不可、1分短いのは可）。 */
    @Test
    void validatesBreakMinutes() {
        assertThatThrownBy(() -> service.create(TestSupport.uniqueName("負"), LocalTime.of(9, 0), LocalTime.of(10, 0),
                -1, Set.of(), DayOfWeek.SUNDAY)).isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.create(TestSupport.uniqueName("全"), LocalTime.of(9, 0), LocalTime.of(10, 0),
                60, Set.of(), DayOfWeek.SUNDAY)).isInstanceOf(BusinessRuleException.class);
        assertThat(service.create(TestSupport.uniqueName("境"), LocalTime.of(9, 0), LocalTime.of(10, 0),
                59, Set.of(), DayOfWeek.SUNDAY)).isNotNull();
        assertThat(service.create(TestSupport.uniqueName("零"), LocalTime.of(9, 0), LocalTime.of(10, 0),
                0, Set.of(), DayOfWeek.SUNDAY)).isNotNull();
    }

    /** 名前は必須・50文字以内・重複不可。法定休日の曜日も必須。 */
    @Test
    void validatesNameAndLegalHoliday() {
        String name = TestSupport.uniqueName("重複");
        create(name);

        assertThatThrownBy(() -> create(name)).isInstanceOf(BusinessRuleException.class).hasMessageContaining("同じ名前");
        assertThatThrownBy(() -> create(" ")).isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> create("あ".repeat(51))).isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.create(TestSupport.uniqueName("法"), LocalTime.of(9, 0), LocalTime.of(18, 0), 60,
                Set.of(), null)).isInstanceOf(BusinessRuleException.class);
    }

    /** 更新できる。自分自身と同じ名前のままの更新は重複にならない。 */
    @Test
    void updatesPattern() {
        WorkPattern p = create(TestSupport.uniqueName("更新"));

        WorkPattern updated = service.update(p.getId(), p.getVersion(), p.getName(), LocalTime.of(10, 0),
                LocalTime.of(19, 0), 90, Set.of(DayOfWeek.MONDAY), DayOfWeek.MONDAY);

        assertThat(updated.getStartTime()).isEqualTo(LocalTime.of(10, 0));
        assertThat(updated.getBreakMinutes()).isEqualTo(90);
        assertThat(updated.getLegalHolidayDay()).isEqualTo(DayOfWeek.MONDAY);
    }

    /** 他の人が先に更新していたら更新できない。 */
    @Test
    void detectsConcurrentUpdate() {
        WorkPattern p = create(TestSupport.uniqueName("競合"));
        long stale = p.getVersion();
        service.update(p.getId(), stale, p.getName(), LocalTime.of(9, 0), LocalTime.of(18, 0), 60, Set.of(), DayOfWeek.SUNDAY);

        assertThatThrownBy(() -> service.update(p.getId(), stale, p.getName(), LocalTime.of(9, 0), LocalTime.of(18, 0),
                60, Set.of(), DayOfWeek.SUNDAY)).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("他の人が先に更新");
    }

    /** 有効・無効を切り替えられる。 */
    @Test
    void togglesActive() {
        WorkPattern p = create(TestSupport.uniqueName("切替"));
        service.setActive(p.getId(), false);
        assertThat(service.get(p.getId()).isActive()).isFalse();

        service.setActive(p.getId(), true);
        assertThat(service.get(p.getId()).isActive()).isTrue();
        assertThat(service.findAll()).extracting(WorkPattern::getId).contains(p.getId());
    }

    /** 名前は50文字ちょうどまで、全角スペースだけの名前は不可、終業が空も不可。 */
    @Test
    void validatesNameBoundaryAndNulls() {
        assertThat(create("あ".repeat(50))).isNotNull();
        assertThatThrownBy(() -> create("\u3000\u3000")).isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.create(TestSupport.uniqueName("終"), LocalTime.of(9, 0), null, 0, Set.of(),
                DayOfWeek.SUNDAY)).isInstanceOf(BusinessRuleException.class);
    }
}
