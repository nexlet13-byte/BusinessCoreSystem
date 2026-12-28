package jp.businesscore.attendance.labor;

import java.time.Clock;
import java.time.Instant;
import java.time.LocalTime;
import jp.businesscore.attendance.closing.MonthClosingRepository;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/** 36協定の設定の参照と変更（変更は管理者の画面だけから呼ぶ）。 */
@Service
@Transactional
public class LaborAgreementService {

    /** 設定のリポジトリ。 */
    private final LaborAgreementRepository settings;

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 時計。 */
    private final Clock clock;

    /** 月の締めのリポジトリ（締めた月がある間は、日付の境界を変えさせない）。 */
    private final MonthClosingRepository closings;

    /**
     * サービスを作る。
     *
     * @param settings  設定のリポジトリ
     * @param employees 社員のリポジトリ
     * @param clock     時計
     * @param closings  月の締めのリポジトリ
     */
    public LaborAgreementService(LaborAgreementRepository settings, EmployeeRepository employees, Clock clock,
                                 MonthClosingRepository closings) {
        this.settings = settings;
        this.employees = employees;
        this.clock = clock;
        this.closings = closings;
    }

    /**
     * 現在の設定を返す。
     *
     * @return 設定
     * @throws NotFoundException 設定の行がないとき（マイグレーションが作るので、通常は起きない）
     */
    @Transactional(readOnly = true)
    public LaborAgreementSettings current() {
        return settings.findById(LaborAgreementSettings.ID)
                .orElseThrow(() -> new NotFoundException("36協定の設定が見つかりません"));
    }

    /**
     * 設定を変更する（代休の期限は、いまの値のまま）。
     *
     * @param hasSpecialClause 特別条項があるか
     * @param yearStartMonth   年の起算月（1〜12）
     * @param dayBoundary      日付の境界（0:00〜12:00、分単位）
     * @param version          画面を開いたときの版
     * @param employeeNo       変更する管理者の社員番号
     * @throws BusinessRuleException 起算月・日付の境界が範囲外のとき、他の人が先に変更したとき、締めた月があるのに日付の境界を変えるとき
     */
    public void update(boolean hasSpecialClause, int yearStartMonth, LocalTime dayBoundary, long version,
                       String employeeNo) {
        apply(hasSpecialClause, yearStartMonth, dayBoundary, null, version, employeeNo);
    }

    /**
     * 設定を変更する。
     *
     * @param hasSpecialClause 特別条項があるか
     * @param yearStartMonth   年の起算月（1〜12）
     * @param dayBoundary      日付の境界（0:00〜12:00、分単位）
     * @param deadlineMonths   代休を取れる期限（休日労働の日から何か月以内か。0〜12、0 は期限なし）
     * @param version          画面を開いたときの版
     * @param employeeNo       変更する管理者の社員番号
     * @throws BusinessRuleException 起算月・日付の境界・期限が範囲外のとき、他の人が先に変更したとき、締めた月があるのに日付の境界を変えるとき
     */
    public void update(boolean hasSpecialClause, int yearStartMonth, LocalTime dayBoundary, int deadlineMonths,
                       long version, String employeeNo) {
        apply(hasSpecialClause, yearStartMonth, dayBoundary, deadlineMonths, version, employeeNo);
    }

    /**
     * 設定を変更する（検査してから、排他ロックを取ったあとに読んだ設定を書き換える）。
     *
     * @param hasSpecialClause 特別条項があるか
     * @param yearStartMonth   年の起算月（1〜12）
     * @param dayBoundary      日付の境界（0:00〜12:00、分単位）
     * @param deadlineMonths   代休を取れる期限（0〜12、0 は期限なし。null ならいまの値のまま）
     * @param version          画面を開いたときの版
     * @param employeeNo       変更する管理者の社員番号
     * @throws BusinessRuleException 値が範囲外のとき、他の人が先に変更したとき、締めた月があるのに日付の境界を変えるとき
     */
    private void apply(boolean hasSpecialClause, int yearStartMonth, LocalTime dayBoundary, Integer deadlineMonths,
                       long version, String employeeNo) {
        if (deadlineMonths != null && (deadlineMonths < 0 || deadlineMonths > 12)) {
            throw new BusinessRuleException("代休の期限は、0〜12か月で指定してください（0は期限なし）。");
        }
        if (yearStartMonth < 1 || yearStartMonth > 12) {
            throw new BusinessRuleException("年の起算月は1〜12で指定してください。");
        }
        if (dayBoundary == null || dayBoundary.getSecond() != 0 || dayBoundary.getNano() != 0
                || dayBoundary.isAfter(LocalTime.NOON)) {
            throw new BusinessRuleException("日付の境界は、0:00〜12:00の、分単位の時刻で指定してください。");
        }
        // 月を締める・打刻や申請を変える側と競合しないよう、排他ロックを取ってから検査する
        closings.lockExclusive();
        LaborAgreementSettings s = current();
        if (!dayBoundary.equals(s.getDayBoundary()) && closings.existsByReopenedAtIsNull()) {
            throw new BusinessRuleException("締めた月があるため、日付の境界は変更できません。先に、締めた月を新しい月から順に再開してください。");
        }
        if (s.getVersion() != version) {
            throw new BusinessRuleException("他の人が先に変更しました。開き直してからやり直してください。");
        }
        Employee by = employees.findByEmployeeNo(employeeNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません"));
        s.update(hasSpecialClause, yearStartMonth, dayBoundary,
                deadlineMonths == null ? s.getCompensatoryDeadlineMonths() : deadlineMonths, by, Instant.now(clock));
        settings.flush();
    }
}
