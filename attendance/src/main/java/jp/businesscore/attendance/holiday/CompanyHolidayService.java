package jp.businesscore.attendance.holiday;

import java.time.LocalDate;
import java.util.List;
import jp.businesscore.attendance.common.BusinessRuleException;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/** 会社の休日の一覧・追加・削除。 */
@Service
@Transactional
public class CompanyHolidayService {

    /** 名前の最大の長さ。 */
    public static final int MAX_NAME_LENGTH = 50;

    /** 会社の休日のリポジトリ。 */
    private final CompanyHolidayRepository holidays;

    /**
     * サービスを作る。
     *
     * @param holidays 会社の休日のリポジトリ
     */
    public CompanyHolidayService(CompanyHolidayRepository holidays) {
        this.holidays = holidays;
    }

    /**
     * 指定した年の休日を返す。
     *
     * @param year 年
     * @return 日付の順の一覧
     */
    @Transactional(readOnly = true)
    public List<CompanyHoliday> findByYear(int year) {
        return holidays.findByHolidayDateBetweenOrderByHolidayDate(
                LocalDate.of(year, 1, 1), LocalDate.of(year, 12, 31));
    }

    /**
     * 休日を追加する。
     *
     * @param date 日付
     * @param name 名前
     * @param kind 種類
     * @return 追加した休日
     * @throws BusinessRuleException 日付・名前・種類が不正なとき、または同じ日付が登録済みのとき
     */
    public CompanyHoliday add(LocalDate date, String name, HolidayKind kind) {
        String trimmed = name == null ? "" : name.strip();
        if (date == null) {
            throw new BusinessRuleException("日付を入力してください。");
        }
        if (trimmed.isEmpty() || trimmed.length() > MAX_NAME_LENGTH) {
            throw new BusinessRuleException("名前は1〜" + MAX_NAME_LENGTH + "文字で入力してください。");
        }
        if (kind == null) {
            throw new BusinessRuleException("種類を選んでください。");
        }
        if (holidays.existsById(date)) {
            throw new BusinessRuleException("この日付は登録済みです。");
        }
        return holidays.save(new CompanyHoliday(date, trimmed, kind));
    }

    /**
     * 休日を削除する（なければ何もしない）。
     *
     * @param date 日付
     */
    public void delete(LocalDate date) {
        holidays.deleteById(date);
    }
}
