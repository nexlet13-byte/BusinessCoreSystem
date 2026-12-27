package jp.businesscore.attendance.summary;

import java.time.YearMonth;
import java.util.ArrayList;
import java.util.List;
import java.util.Map;

/**
 * 時間外労働の上限（36協定）の判定（純粋な計算。警告だけで、打刻は止めない）。
 *
 * <p>時間外 T は法定労働時間を超えた分（法定休日の労働を含まない）、休日労働 H は法定休日の労働。
 * 公式資料（厚生労働省「時間外労働の上限規制 わかりやすい解説」2023.02）の上限：
 * 原則 月45時間・年360時間。特別条項があっても 年720時間以内、T+H が月100時間未満、
 * T+H の2〜6か月平均が80時間以内、月45時間超は年6回まで。
 */
public final class OvertimeLimits {

    /** 原則の月の上限（45時間、分）。 */
    public static final int MONTH_LIMIT = 45 * 60;

    /** 原則の年の上限（360時間、分）。 */
    public static final int YEAR_LIMIT = 360 * 60;

    /** 特別条項があっても守る年の上限（720時間、分）。 */
    public static final int YEAR_SPECIAL_LIMIT = 720 * 60;

    /** T+H が達してはならない月の値（100時間、分）。 */
    public static final int MONTH_COMBINED_LIMIT = 100 * 60;

    /** T+H の2〜6か月平均の上限（80時間、分）。 */
    public static final int AVERAGE_LIMIT = 80 * 60;

    /** 特別条項で、月45時間を超えてよい月数（年6回）。 */
    public static final int SPECIAL_MONTHS = 6;

    /** 「接近」とする割合（月45時間・年360時間の8割）。 */
    private static final double NEAR_RATIO = 0.8;

    /**
     * 構築できない（関数だけを持つ）。
     */
    private OvertimeLimits() {
    }

    /**
     * 1か月の判定を出す。
     *
     * @param totals          月ごとの合計（対象の月と、その前の月。足りない月は0として扱う）
     * @param target          判定する月
     * @param hasSpecialClause 特別条項があるか
     * @param yearStartMonth  年の起算の月（1〜12。36協定の対象期間の最初の月）
     * @return 判定
     */
    public static LimitResult evaluate(Map<YearMonth, MonthTotals> totals, YearMonth target,
                                       boolean hasSpecialClause, int yearStartMonth) {
        List<String> messages = new ArrayList<>();
        LimitLevel level = LimitLevel.OK;

        int t = overtime(totals, target);
        int h = holiday(totals, target);

        YearMonth yearStart = yearStart(target, yearStartMonth);
        int yearT = 0;
        int exceedMonths = 0;
        for (YearMonth m = yearStart; !m.isAfter(target); m = m.plusMonths(1)) {
            yearT += overtime(totals, m);
            if (overtime(totals, m) > MONTH_LIMIT) {
                exceedMonths++;
            }
        }

        if (hasSpecialClause && exceedMonths > SPECIAL_MONTHS) {
            level = worst(level, LimitLevel.VIOLATION);
            messages.add("この年に月45時間を超えた月が" + exceedMonths + "回になりました（特別条項でも年6回まで）。");
        }
        if (t > MONTH_LIMIT) {
            if (!hasSpecialClause) {
                level = worst(level, LimitLevel.VIOLATION);
                messages.add("時間外が月45時間を超えています（特別条項がありません）。");
            } else if (exceedMonths <= SPECIAL_MONTHS) {
                level = worst(level, LimitLevel.CAUTION);
                messages.add("時間外が月45時間を超えています（特別条項が必要。年" + exceedMonths + "回目）。");
            }
        } else if (t >= MONTH_LIMIT * NEAR_RATIO) {
            level = worst(level, LimitLevel.NEAR);
            messages.add("時間外が月45時間の8割以上です。");
        }

        if (yearT > YEAR_SPECIAL_LIMIT) {
            level = worst(level, LimitLevel.VIOLATION);
            messages.add("年の時間外が720時間を超えています。");
        } else if (yearT > YEAR_LIMIT) {
            if (!hasSpecialClause) {
                level = worst(level, LimitLevel.VIOLATION);
                messages.add("年の時間外が360時間を超えています（特別条項がありません）。");
            } else {
                level = worst(level, LimitLevel.CAUTION);
                messages.add("年の時間外が360時間を超えています（特別条項が必要）。");
            }
        } else if (yearT >= YEAR_LIMIT * NEAR_RATIO) {
            level = worst(level, LimitLevel.NEAR);
            messages.add("年の時間外が360時間の8割以上です。");
        }

        if (t + h >= MONTH_COMBINED_LIMIT) {
            level = worst(level, LimitLevel.VIOLATION);
            messages.add("時間外と休日労働の合計が月100時間以上です（100時間未満にする必要があります）。");
        }
        for (int k = 2; k <= 6; k++) {
            int sum = 0;
            for (int i = 0; i < k; i++) {
                YearMonth m = target.minusMonths(i);
                sum += overtime(totals, m) + holiday(totals, m);
            }
            if (sum > AVERAGE_LIMIT * k) {
                level = worst(level, LimitLevel.VIOLATION);
                messages.add("時間外と休日労働の" + k + "か月平均が80時間を超えています。");
                break;
            }
        }
        return new LimitResult(level, messages);
    }

    /**
     * 月が属する「年」（36協定の対象期間）の最初の月を返す。
     *
     * @param month          月
     * @param yearStartMonth 年の起算月（1〜12）
     * @return 年の最初の月
     */
    public static YearMonth yearStart(YearMonth month, int yearStartMonth) {
        return month.getMonthValue() >= yearStartMonth
                ? YearMonth.of(month.getYear(), yearStartMonth)
                : YearMonth.of(month.getYear() - 1, yearStartMonth);
    }

    /**
     * 月の時間外（60時間超を含む）を返す。
     *
     * @param totals 月ごとの合計
     * @param m      月
     * @return 分（なければ0）
     */
    private static int overtime(Map<YearMonth, MonthTotals> totals, YearMonth m) {
        MonthTotals t = totals.get(m);
        return t == null ? 0 : t.overtime();
    }

    /**
     * 月の休日労働を返す。
     *
     * @param totals 月ごとの合計
     * @param m      月
     * @return 分（なければ0）
     */
    private static int holiday(Map<YearMonth, MonthTotals> totals, YearMonth m) {
        MonthTotals t = totals.get(m);
        return t == null ? 0 : t.holiday();
    }

    /**
     * 重いほうの判定を返す。
     *
     * @param a 判定
     * @param b 判定
     * @return 重いほう
     */
    private static LimitLevel worst(LimitLevel a, LimitLevel b) {
        return a.compareTo(b) >= 0 ? a : b;
    }
}
