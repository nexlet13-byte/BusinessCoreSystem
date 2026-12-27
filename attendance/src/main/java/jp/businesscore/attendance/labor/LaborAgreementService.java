package jp.businesscore.attendance.labor;

import java.time.Clock;
import java.time.Instant;
import java.time.LocalTime;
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

    /**
     * サービスを作る。
     *
     * @param settings  設定のリポジトリ
     * @param employees 社員のリポジトリ
     * @param clock     時計
     */
    public LaborAgreementService(LaborAgreementRepository settings, EmployeeRepository employees, Clock clock) {
        this.settings = settings;
        this.employees = employees;
        this.clock = clock;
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
     * 設定を変更する。
     *
     * @param hasSpecialClause 特別条項があるか
     * @param yearStartMonth   年の起算月（1〜12）
     * @param dayBoundary      日付の境界（0:00〜12:00、分単位）
     * @param version          画面を開いたときの版
     * @param employeeNo       変更する管理者の社員番号
     * @throws BusinessRuleException 起算月・日付の境界が範囲外のとき、他の人が先に変更したとき
     */
    public void update(boolean hasSpecialClause, int yearStartMonth, LocalTime dayBoundary, long version,
                       String employeeNo) {
        if (yearStartMonth < 1 || yearStartMonth > 12) {
            throw new BusinessRuleException("年の起算月は1〜12で指定してください。");
        }
        if (dayBoundary == null || dayBoundary.getSecond() != 0 || dayBoundary.getNano() != 0
                || dayBoundary.isAfter(LocalTime.NOON)) {
            throw new BusinessRuleException("日付の境界は、0:00〜12:00の、分単位の時刻で指定してください。");
        }
        LaborAgreementSettings s = current();
        if (s.getVersion() != version) {
            throw new BusinessRuleException("他の人が先に変更しました。開き直してからやり直してください。");
        }
        Employee by = employees.findByEmployeeNo(employeeNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません"));
        s.update(hasSpecialClause, yearStartMonth, dayBoundary, by, Instant.now(clock));
        settings.flush();
    }
}
