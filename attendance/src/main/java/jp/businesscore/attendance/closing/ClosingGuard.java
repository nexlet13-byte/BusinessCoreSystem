package jp.businesscore.attendance.closing;

import java.time.Clock;
import java.time.Instant;
import java.time.LocalDate;
import java.time.LocalDateTime;
import java.time.LocalTime;
import java.time.YearMonth;
import java.util.Arrays;
import java.util.Collection;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Objects;
import java.util.Set;
import jp.businesscore.attendance.common.BusinessRuleException;
import org.springframework.stereotype.Component;
import org.springframework.transaction.annotation.Propagation;
import org.springframework.transaction.annotation.Transactional;

/**
 * 締めた月の記録・申請の変更を断る検査。打刻・申請の提出と承認が、変更の前に呼ぶ。
 *
 * <p>検査の前に、共有ロックを取る（トランザクションの終わりまで続く）。月を締める側は排他ロックを取るので、
 * 変更の途中で締めが入ることも、締めの途中で変更が入ることもない。呼び出し側のトランザクションの中で使う。
 */
@Component
@Transactional(propagation = Propagation.MANDATORY)
public class ClosingGuard {

    /** 締めのリポジトリ。 */
    private final MonthClosingRepository closings;

    /** 時計（タイムゾーンに使う）。 */
    private final Clock clock;

    /**
     * 検査を作る。
     *
     * @param closings 締めのリポジトリ
     * @param clock    時計
     */
    public ClosingGuard(MonthClosingRepository closings, Clock clock) {
        this.closings = closings;
        this.clock = clock;
    }

    /**
     * 時刻（打刻の出勤・退勤など）が属する勤務日の月を返す。勤務日は、時刻から日付の境界を引いた日付。
     *
     * @param time 時刻
     * @return 月
     */
    public YearMonth monthOf(Instant time) {
        return monthOf(time, closings.currentDayBoundary());
    }

    /**
     * 時刻が属する勤務日の月を、日付の境界を指定して返す。
     *
     * @param time     時刻
     * @param boundary 日付の境界
     * @return 月
     */
    private YearMonth monthOf(Instant time, LocalTime boundary) {
        LocalDateTime local = LocalDateTime.ofInstant(time, clock.getZone());
        return YearMonth.from(local.minusSeconds(boundary.toSecondOfDay()));
    }

    /**
     * 時刻たちの月が、どれも締められていないことを確かめる（null は無視する）。
     *
     * @param times 時刻たち
     * @throws BusinessRuleException 締めた月があるとき
     */
    public void requireOpenAt(Instant... times) {
        if (Arrays.stream(times).allMatch(Objects::isNull)) {
            return;
        }
        // 先にロックを取ってから、日付の境界を読む（境界の変更を待った場合に、古い値で判断しない）
        closings.lockShared();
        LocalTime boundary = closings.currentDayBoundary();
        Set<YearMonth> months = new LinkedHashSet<>();
        for (Instant t : times) {
            if (t != null) {
                months.add(monthOf(t, boundary));
            }
        }
        requireOpenLocked(months);
    }

    /**
     * 日付の範囲（休暇・時間外など）の月が、どれも締められていないことを確かめる。
     *
     * @param first 最初の日
     * @param last  最後の日（含む）
     * @throws BusinessRuleException 締めた月があるとき
     */
    public void requireOpenDates(LocalDate first, LocalDate last) {
        Set<YearMonth> months = new LinkedHashSet<>();
        for (YearMonth m = YearMonth.from(first); !m.isAfter(YearMonth.from(last)); m = m.plusMonths(1)) {
            months.add(m);
        }
        requireOpen(months);
    }

    /**
     * 月たちが、どれも締められていないことを確かめる。
     *
     * @param months 月たち
     * @throws BusinessRuleException 締めた月があるとき
     */
    public void requireOpen(Collection<YearMonth> months) {
        if (months.isEmpty()) {
            return;
        }
        closings.lockShared();
        requireOpenLocked(months);
    }

    /**
     * 共有ロックを取ったあとに、月たちに有効な締めがないことを確かめる。
     *
     * @param months 月たち
     * @throws BusinessRuleException 締めた月があるとき
     */
    private void requireOpenLocked(Collection<YearMonth> months) {
        List<MonthClosing> closed = closings.findByMonthInAndReopenedAtIsNull(
                months.stream().map(m -> m.atDay(1)).toList());
        if (!closed.isEmpty()) {
            YearMonth m = closed.stream().map(MonthClosing::getMonth).sorted().findFirst().orElseThrow();
            throw new BusinessRuleException(m.getYear() + "年" + m.getMonthValue()
                    + "月は締め済みのため、変更できません。変更が必要なときは、管理者に月の再開を依頼してください。");
        }
    }
}
