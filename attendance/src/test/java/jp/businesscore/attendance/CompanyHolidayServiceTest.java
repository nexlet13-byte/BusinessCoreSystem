package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.time.LocalDate;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.holiday.CompanyHoliday;
import jp.businesscore.attendance.holiday.CompanyHolidayService;
import jp.businesscore.attendance.holiday.HolidayKind;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;

/** 会社の休日の追加・一覧・削除の規則を確かめる。他のテストと日付が重ならないよう、遠い年（2150年代）を使う。 */
@SpringBootTest
@Import(PostgresTestConfig.class)
class CompanyHolidayServiceTest {

    /** 会社の休日のサービス。 */
    @Autowired
    private CompanyHolidayService service;

    /** 追加した休日が、その年の一覧に日付の順で出て、削除すると消える。 */
    @Test
    void addsListsAndDeletes() {
        service.add(LocalDate.of(2150, 5, 5), "こどもの日", HolidayKind.SCHEDULED);
        service.add(LocalDate.of(2150, 1, 1), " 元日 ", HolidayKind.SCHEDULED);
        service.add(LocalDate.of(2151, 1, 1), "翌年", HolidayKind.LEGAL);

        assertThat(service.findByYear(2150)).extracting(CompanyHoliday::getName).containsExactly("元日", "こどもの日");
        assertThat(service.findByYear(2151)).extracting(CompanyHoliday::getKind).containsExactly(HolidayKind.LEGAL);

        service.delete(LocalDate.of(2150, 1, 1));
        assertThat(service.findByYear(2150)).extracting(CompanyHoliday::getName).containsExactly("こどもの日");
        service.delete(LocalDate.of(2150, 1, 1));
    }

    /** 年の境目（1月1日と12月31日）の休日が、その年の一覧に入る。 */
    @Test
    void includesYearBoundaries() {
        service.add(LocalDate.of(2152, 1, 1), "年始", HolidayKind.SCHEDULED);
        service.add(LocalDate.of(2152, 12, 31), "大晦日", HolidayKind.SCHEDULED);

        assertThat(service.findByYear(2152)).hasSize(2);
        assertThat(service.findByYear(2151)).extracting(CompanyHoliday::getName).doesNotContain("年始");
        assertThat(service.findByYear(2153)).extracting(CompanyHoliday::getName).doesNotContain("大晦日");
    }

    /** 同じ日付は追加できない。日付・名前・種類は必須で、名前は50文字以内。 */
    @Test
    void validatesInput() {
        service.add(LocalDate.of(2154, 3, 3), "ひな祭り", HolidayKind.SCHEDULED);

        assertThatThrownBy(() -> service.add(LocalDate.of(2154, 3, 3), "別名", HolidayKind.LEGAL))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("登録済み");
        assertThatThrownBy(() -> service.add(null, "名前", HolidayKind.SCHEDULED)).isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.add(LocalDate.of(2154, 4, 4), " ", HolidayKind.SCHEDULED))
                .isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.add(LocalDate.of(2154, 4, 4), "あ".repeat(51), HolidayKind.SCHEDULED))
                .isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.add(LocalDate.of(2154, 4, 4), "名前", null))
                .isInstanceOf(BusinessRuleException.class);
        assertThat(service.add(LocalDate.of(2154, 4, 4), "あ".repeat(50), HolidayKind.SCHEDULED)).isNotNull();
    }
}
