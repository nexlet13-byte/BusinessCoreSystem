package jp.businesscore.attendance.workpattern;

import java.time.DayOfWeek;
import java.time.Duration;
import java.time.LocalTime;
import java.util.List;
import java.util.Set;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/** 勤務区分の登録・更新・有効無効の切り替え（値の検査もここで行う）。 */
@Service
@Transactional
public class WorkPatternService {

    /** 名前の最大の長さ。 */
    public static final int MAX_NAME_LENGTH = 50;

    /** 勤務区分のリポジトリ。 */
    private final WorkPatternRepository patterns;

    /**
     * サービスを作る。
     *
     * @param patterns 勤務区分のリポジトリ
     */
    public WorkPatternService(WorkPatternRepository patterns) {
        this.patterns = patterns;
    }

    /**
     * 全部の勤務区分を返す。
     *
     * @return 名前の順の一覧
     */
    @Transactional(readOnly = true)
    public List<WorkPattern> findAll() {
        return patterns.findAllByOrderByName();
    }

    /**
     * 有効な勤務区分を返す（社員の登録・編集の選択肢）。
     *
     * @return 名前の順の一覧
     */
    @Transactional(readOnly = true)
    public List<WorkPattern> findActive() {
        return patterns.findByActiveTrueOrderByName();
    }

    /**
     * 勤務区分を1件取得する。
     *
     * @param id 主キー
     * @return 勤務区分
     * @throws NotFoundException 見つからないとき
     */
    @Transactional(readOnly = true)
    public WorkPattern get(Long id) {
        return patterns.findById(id).orElseThrow(() -> new NotFoundException("勤務区分 " + id));
    }

    /**
     * 勤務区分を登録する。
     *
     * @param name            名前
     * @param startTime       始業時刻
     * @param endTime         終業時刻
     * @param breakMinutes    休憩（分）
     * @param scheduledOffDays 所定休日の曜日
     * @param legalHolidayDay 法定休日の曜日
     * @return 登録した勤務区分
     * @throws BusinessRuleException 値が規則に反するとき
     */
    public WorkPattern create(String name, LocalTime startTime, LocalTime endTime, int breakMinutes,
                              Set<DayOfWeek> scheduledOffDays, DayOfWeek legalHolidayDay) {
        String trimmed = validate(null, name, startTime, endTime, breakMinutes, legalHolidayDay);
        return patterns.save(new WorkPattern(trimmed, startTime, endTime, breakMinutes,
                scheduledOffDays == null ? Set.of() : scheduledOffDays, legalHolidayDay));
    }

    /**
     * 勤務区分を更新する。
     *
     * @param id              主キー
     * @param expectedVersion 画面を開いたときの版（他の人が先に更新していたら失敗させる）
     * @param name            名前
     * @param startTime       始業時刻
     * @param endTime         終業時刻
     * @param breakMinutes    休憩（分）
     * @param scheduledOffDays 所定休日の曜日
     * @param legalHolidayDay 法定休日の曜日
     * @return 更新した勤務区分
     * @throws BusinessRuleException 値が規則に反するとき、または他の人が先に更新したとき
     */
    public WorkPattern update(Long id, long expectedVersion, String name, LocalTime startTime, LocalTime endTime,
                              int breakMinutes, Set<DayOfWeek> scheduledOffDays, DayOfWeek legalHolidayDay) {
        WorkPattern p = get(id);
        if (p.getVersion() != expectedVersion) {
            throw new BusinessRuleException("他の人が先に更新しました。開き直してからやり直してください。");
        }
        String trimmed = validate(id, name, startTime, endTime, breakMinutes, legalHolidayDay);
        p.update(trimmed, startTime, endTime, breakMinutes,
                scheduledOffDays == null ? Set.of() : scheduledOffDays, legalHolidayDay);
        return patterns.saveAndFlush(p);
    }

    /**
     * 有効・無効を切り替える。
     *
     * @param id     主キー
     * @param active 有効にするなら true
     */
    public void setActive(Long id, boolean active) {
        get(id).setActive(active);
    }

    /**
     * 値を検査し、前後の空白を除いた名前を返す。
     *
     * @param id              更新対象の主キー（新規なら null）
     * @param name            名前
     * @param startTime       始業時刻
     * @param endTime         終業時刻
     * @param breakMinutes    休憩（分）
     * @param legalHolidayDay 法定休日の曜日
     * @return 空白を除いた名前
     */
    private String validate(Long id, String name, LocalTime startTime, LocalTime endTime, int breakMinutes,
                            DayOfWeek legalHolidayDay) {
        String trimmed = name == null ? "" : name.trim();
        if (trimmed.isEmpty() || trimmed.length() > MAX_NAME_LENGTH) {
            throw new BusinessRuleException("名前は1〜" + MAX_NAME_LENGTH + "文字で入力してください。");
        }
        if (patterns.existsByNameAndIdNot(trimmed, id == null ? -1L : id)) {
            throw new BusinessRuleException("同じ名前の勤務区分があります。");
        }
        if (startTime == null || endTime == null || !endTime.isAfter(startTime)) {
            throw new BusinessRuleException("終業時刻は始業時刻より後にしてください（日またぎの勤務区分は扱いません）。");
        }
        if (breakMinutes < 0 || Duration.between(startTime, endTime).toMinutes() <= breakMinutes) {
            throw new BusinessRuleException("休憩は0分以上で、始業から終業までの時間より短くしてください。");
        }
        if (legalHolidayDay == null) {
            throw new BusinessRuleException("法定休日の曜日を選んでください。");
        }
        return trimmed;
    }
}
