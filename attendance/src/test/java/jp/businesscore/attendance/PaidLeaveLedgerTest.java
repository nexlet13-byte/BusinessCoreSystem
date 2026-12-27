package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;

import java.math.BigDecimal;
import java.time.LocalDate;
import java.util.List;
import jp.businesscore.attendance.paidleave.PaidLeaveLedger;
import jp.businesscore.attendance.paidleave.PaidLeaveLedger.GrantRow;
import jp.businesscore.attendance.paidleave.PaidLeaveLedger.LeaveRow;
import jp.businesscore.attendance.paidleave.PaidLeaveLedger.Result;
import org.junit.jupiter.api.Test;

/** 年次有給休暇を付与から差し引く計算（期限の早い付与から・開始日で判定・超えた分の扱い）を確かめる。 */
class PaidLeaveLedgerTest {

    /**
     * 付与の行を作る（消滅する日は、基準日の2年後）。
     *
     * @param id   主キー
     * @param on   基準日
     * @param days 日数
     * @return 行
     */
    private static GrantRow grant(long id, LocalDate on, String days) {
        return new GrantRow(id, on, on.plusYears(2), new BigDecimal(days));
    }

    /**
     * 休暇の行を作る（1日だけ）。
     *
     * @param id   主キー
     * @param on   日付
     * @param days 日数
     * @return 行
     */
    private static LeaveRow leave(long id, LocalDate on, String days) {
        return new LeaveRow(id, on, on, new BigDecimal(days), false);
    }

    /** 消滅する日が早い付与（古い付与）から差し引く。 */
    @Test
    void takesFromEarliestExpiringGrantFirst() {
        GrantRow old = grant(1, LocalDate.of(2025, 4, 1), "10");
        GrantRow recent = grant(2, LocalDate.of(2026, 4, 1), "11");
        Result r = PaidLeaveLedger.allocate(List.of(recent, old), List.of(leave(10, LocalDate.of(2026, 6, 1), "3")));

        assertThat(r.used(1L)).isEqualByComparingTo("3");
        assertThat(r.used(2L)).isEqualByComparingTo("0");
        assertThat(r.uncovered()).isEqualByComparingTo("0");
    }

    /** 古い付与が足りなければ、残りを次の付与から差し引く（1つの休暇が2つの付与にまたがる）。 */
    @Test
    void spillsOverToNextGrant() {
        GrantRow old = grant(1, LocalDate.of(2025, 4, 1), "2");
        GrantRow recent = grant(2, LocalDate.of(2026, 4, 1), "11");
        Result r = PaidLeaveLedger.allocate(List.of(old, recent), List.of(leave(10, LocalDate.of(2026, 6, 1), "3.5")));

        assertThat(r.used(1L)).isEqualByComparingTo("2");
        assertThat(r.used(2L)).isEqualByComparingTo("1.5");
        assertThat(r.usesByGrant().get(2L)).hasSize(1);
    }

    /** 時効で消えた付与（開始日が消滅する日以後）は使えない。消滅する日の前日までは使える。 */
    @Test
    void expiredGrantIsNotUsable() {
        GrantRow old = grant(1, LocalDate.of(2024, 4, 1), "10");
        GrantRow recent = grant(2, LocalDate.of(2026, 4, 1), "11");
        Result onLastDay = PaidLeaveLedger.allocate(List.of(old, recent), List.of(leave(10, LocalDate.of(2026, 3, 31), "1")));
        assertThat(onLastDay.used(1L)).isEqualByComparingTo("1");

        Result onExpiryDay = PaidLeaveLedger.allocate(List.of(old, recent), List.of(leave(10, LocalDate.of(2026, 4, 1), "1")));
        assertThat(onExpiryDay.used(1L)).isEqualByComparingTo("0");
        assertThat(onExpiryDay.used(2L)).isEqualByComparingTo("1");
    }

    /** 基準日より前の休暇は、その付与を使えない（付与を超えた分になる）。基準日の当日からは使える。 */
    @Test
    void grantIsNotUsableBeforeItsDate() {
        GrantRow g = grant(1, LocalDate.of(2026, 10, 1), "10");
        Result before = PaidLeaveLedger.allocate(List.of(g), List.of(leave(10, LocalDate.of(2026, 9, 30), "1")));
        assertThat(before.uncovered()).isEqualByComparingTo("1");
        assertThat(before.uncoveredByLeave()).containsOnlyKeys(10L);
        assertThat(before.used(1L)).isEqualByComparingTo("0");

        Result onDay = PaidLeaveLedger.allocate(List.of(g), List.of(leave(10, LocalDate.of(2026, 10, 1), "1")));
        assertThat(onDay.uncovered()).isEqualByComparingTo("0");
    }

    /** 付与より多く取っていれば、超えた分が残る（半日の 0.5 も数える）。 */
    @Test
    void overdrawIsKept() {
        GrantRow g = grant(1, LocalDate.of(2026, 4, 1), "1");
        Result r = PaidLeaveLedger.allocate(List.of(g), List.of(leave(10, LocalDate.of(2026, 6, 1), "1"),
                leave(11, LocalDate.of(2026, 6, 2), "0.5")));
        assertThat(r.used(1L)).isEqualByComparingTo("1");
        assertThat(r.uncovered()).isEqualByComparingTo("0.5");
        assertThat(r.uncoveredByLeave()).containsOnlyKeys(11L);
    }

    /** 休暇は開始日の順に差し引く（渡す順に依らない）。 */
    @Test
    void leavesAreProcessedInDateOrder() {
        GrantRow g = grant(1, LocalDate.of(2026, 4, 1), "1");
        Result r = PaidLeaveLedger.allocate(List.of(g), List.of(leave(11, LocalDate.of(2026, 6, 2), "1"),
                leave(10, LocalDate.of(2026, 6, 1), "1")));
        // 先の日付（id 10）が付与を使い、後の日付（id 11）が超えた分になる
        assertThat(r.uncoveredByLeave()).containsOnlyKeys(11L);
    }

    /** 付与がなければ、すべて超えた分。付与も休暇もなければ空。 */
    @Test
    void emptyCases() {
        assertThat(PaidLeaveLedger.allocate(List.of(), List.of(leave(1, LocalDate.of(2026, 6, 1), "1"))).uncovered())
                .isEqualByComparingTo("1");
        Result none = PaidLeaveLedger.allocate(List.of(), List.of());
        assertThat(none.uncovered()).isEqualByComparingTo("0");
        assertThat(none.used(99L)).isEqualByComparingTo("0");
    }
}
