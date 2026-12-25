package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.time.LocalDate;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.holiday.CompanyHoliday;
import jp.businesscore.attendance.holiday.CompanyHolidayRepository;
import jp.businesscore.attendance.holiday.CompanyHolidayService;
import jp.businesscore.attendance.holiday.HolidayKind;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.dao.DataIntegrityViolationException;

/** 会社の休日の登録・削除・年ごとの一覧を確かめる。 */
@SpringBootTest
@Import(PostgresTestConfig.class)
class CompanyHolidayServiceTest {

    /** 休日のサービス。 */
    @Autowired
    private CompanyHolidayService service;

    /** 休日のリポジトリ。 */
    @Autowired
    private CompanyHolidayRepository repository;

    /** 登録した休日が、その年の一覧に日付順で出る。ほかの年は出ない。 */
    @Test
    void addsAndListsByYear() {
        LocalDate d1 = LocalDate.of(2150, 5, 3);
        LocalDate d0 = LocalDate.of(2150, 1, 1);
        LocalDate other = LocalDate.of(2151, 1, 1);
        service.add(d1, "憲法記念日", HolidayKind.SCHEDULED);
        service.add(d0, "元日", HolidayKind.SCHEDULED);
        service.add(other, "翌年", HolidayKind.LEGAL);

        assertThat(service.findByYear(2150)).extracting(CompanyHoliday::getHolidayDate).containsExactly(d0, d1);
    }

    /** 同じ日付は二重に登録できない。 */
    @Test
    void rejectsDuplicateDate() {
        LocalDate d = LocalDate.of(2152, 2, 2);
        service.add(d, "休日", HolidayKind.SCHEDULED);

        assertThatThrownBy(() -> service.add(d, "別の名前", HolidayKind.LEGAL))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("登録済み");
    }

    /** 日付・名前・種類の不正を断る。名前の前後の空白は取り除く。 */
    @Test
    void validatesInput() {
        LocalDate d = LocalDate.of(2153, 3, 3);
        assertThatThrownBy(() -> service.add(null, "a", HolidayKind.LEGAL)).isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.add(d, "  ", HolidayKind.LEGAL)).isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.add(d, "x".repeat(CompanyHolidayService.MAX_NAME_LENGTH + 1),
                HolidayKind.LEGAL)).isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.add(d, "a", null)).isInstanceOf(BusinessRuleException.class);

        assertThat(service.add(d, "  春分  ", HolidayKind.SCHEDULED).getName()).isEqualTo("春分");
    }

    /** 削除でき、ない日付の削除は何も起こさない。 */
    @Test
    void deletes() {
        LocalDate d = LocalDate.of(2154, 4, 4);
        service.add(d, "休日", HolidayKind.SCHEDULED);
        service.delete(d);

        assertThat(repository.existsById(d)).isFalse();
        service.delete(d);
    }

    /** 事前の確認をすり抜けた同時の登録でも、上書きではなく失敗になる（新規行として挿入するため）。 */
    @Test
    void repositoryRefusesSilentOverwrite() {
        LocalDate d = LocalDate.of(2155, 5, 5);
        repository.saveAndFlush(new CompanyHoliday(d, "最初", HolidayKind.SCHEDULED));

        assertThatThrownBy(() -> repository.saveAndFlush(new CompanyHoliday(d, "二番目", HolidayKind.LEGAL)))
                .isInstanceOf(DataIntegrityViolationException.class);
        assertThat(repository.findById(d).orElseThrow().getName()).isEqualTo("最初");
    }
}
