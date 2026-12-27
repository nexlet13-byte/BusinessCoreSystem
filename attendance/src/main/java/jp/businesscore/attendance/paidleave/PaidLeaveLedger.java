package jp.businesscore.attendance.paidleave;

import java.math.BigDecimal;
import java.time.LocalDate;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.HashMap;
import java.util.List;
import java.util.Map;

/**
 * 年次有給休暇を、付与から差し引く計算（画面にも DB にも依らない、純粋な規則）。
 *
 * <p>休暇を開始日の順に並べ、それぞれを、開始日に有効な付与（基準日以後で、時効で消える日より前）のうち
 * 消滅する日が早いものから差し引く。どの付与でも足りない分は「付与を超えた分」として残す
 * （入社日の登録前に取った休暇など、既存のデータを壊さないため）。
 * 休暇が2つの付与の有効期間にまたがるときも、開始日だけで判定する（按分はしない）。
 */
public final class PaidLeaveLedger {

    /** 付与の行（計算に必要な値だけ）。 */
    public record GrantRow(Long id, LocalDate grantedOn, LocalDate expiresOn, BigDecimal days) {
    }

    /** 休暇の行（計算に必要な値だけ）。 */
    public record LeaveRow(Long id, LocalDate start, LocalDate end, BigDecimal days, boolean pending) {
    }

    /** 1つの付与から、1つの休暇に差し引いた日数。 */
    public record Use(LeaveRow leave, BigDecimal days) {
    }

    /**
     * 差し引きの結果。
     *
     * @param usesByGrant   付与ごとの、差し引いた休暇（休暇の開始日の順）
     * @param uncoveredByLeave 休暇ごとの、付与を超えた日数（超えなかった休暇は入らない）
     */
    public record Result(Map<Long, List<Use>> usesByGrant, Map<Long, BigDecimal> uncoveredByLeave) {

        /**
         * 付与から差し引いた日数の合計を返す。
         *
         * @param grantId 付与の主キー
         * @return 使った日数
         */
        public BigDecimal used(Long grantId) {
            return usesByGrant.getOrDefault(grantId, List.of()).stream().map(Use::days)
                    .reduce(BigDecimal.ZERO, BigDecimal::add);
        }

        /**
         * 付与を超えた日数の合計を返す。
         *
         * @return 日数（超えていなければ 0）
         */
        public BigDecimal uncovered() {
            return uncoveredByLeave.values().stream().reduce(BigDecimal.ZERO, BigDecimal::add);
        }
    }

    /** 使わない（static のメソッドだけの道具）。 */
    private PaidLeaveLedger() {
    }

    /**
     * 休暇を付与から差し引く。
     *
     * @param grants 付与（取り消されていないもの）
     * @param leaves 休暇（申請中か承認済みで、取り消されていないもの）
     * @return 差し引きの結果
     */
    public static Result allocate(List<GrantRow> grants, List<LeaveRow> leaves) {
        Map<Long, BigDecimal> left = new HashMap<>();
        Map<Long, List<Use>> uses = new HashMap<>();
        for (GrantRow g : grants) {
            left.put(g.id(), g.days());
            uses.put(g.id(), new ArrayList<>());
        }
        List<GrantRow> byExpiry = grants.stream()
                .sorted(Comparator.comparing(GrantRow::expiresOn).thenComparing(GrantRow::grantedOn)
                        .thenComparing(GrantRow::id))
                .toList();
        Map<Long, BigDecimal> uncovered = new HashMap<>();
        List<LeaveRow> ordered = leaves.stream()
                .sorted(Comparator.comparing(LeaveRow::start).thenComparing(LeaveRow::id)).toList();
        for (LeaveRow leave : ordered) {
            BigDecimal need = leave.days();
            for (GrantRow g : byExpiry) {
                if (need.signum() <= 0) {
                    break;
                }
                boolean valid = !leave.start().isBefore(g.grantedOn()) && leave.start().isBefore(g.expiresOn());
                BigDecimal available = left.get(g.id());
                if (!valid || available.signum() <= 0) {
                    continue;
                }
                BigDecimal take = need.min(available);
                left.put(g.id(), available.subtract(take));
                uses.get(g.id()).add(new Use(leave, take));
                need = need.subtract(take);
            }
            if (need.signum() > 0) {
                uncovered.put(leave.id(), need);
            }
        }
        return new Result(uses, uncovered);
    }
}
