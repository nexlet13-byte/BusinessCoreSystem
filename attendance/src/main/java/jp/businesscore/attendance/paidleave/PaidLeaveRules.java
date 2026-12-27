package jp.businesscore.attendance.paidleave;

import java.math.BigDecimal;
import java.time.DayOfWeek;
import java.time.Duration;
import java.time.LocalDate;
import java.util.EnumSet;
import java.util.Set;
import jp.businesscore.attendance.workpattern.WorkPattern;

/**
 * 年次有給休暇の付与日数の表と、付与の日付の計算（画面にも DB にも依らない、純粋な規則）。
 *
 * <p>数字の出典は、厚生労働省「年5日の年次有給休暇の確実な取得 わかりやすい解説」（2023.02）と
 * 「年次有給休暇制度の概要等」。設計書 11 に、出典の URL と確認した日を載せている。
 */
public final class PaidLeaveRules {

    /** 通常の労働者の付与日数（継続勤務 6か月・1年6か月・…・6年6か月以上の順）。 */
    private static final int[] REGULAR = {10, 11, 12, 14, 16, 18, 20};

    /**
     * 比例付与の付与日数。行は週所定労働日数が 4・3・2・1 日、列は継続勤務 6か月・…・6年6か月以上の順。
     * （週所定労働日数が4日以下で、週所定労働時間が30時間未満の労働者が対象）
     */
    private static final int[][] PROPORTIONAL = {
        {7, 8, 9, 10, 12, 13, 15},
        {5, 6, 6, 8, 9, 10, 11},
        {3, 4, 4, 5, 6, 6, 7},
        {1, 2, 2, 2, 3, 3, 3},
    };

    /** 比例付与の対象になる週所定労働時間の上限（この時間未満）。 */
    private static final Duration PROPORTIONAL_HOURS_LIMIT = Duration.ofHours(30);

    /** 比例付与の対象になる週所定労働日数の上限（この日数以下）。 */
    private static final int PROPORTIONAL_DAYS_LIMIT = 4;

    /** 最初の付与までの月数（雇入れの日から6か月）。 */
    public static final int FIRST_GRANT_MONTHS = 6;

    /** 付与の間隔の月数（以後は1年ごと）。 */
    public static final int GRANT_INTERVAL_MONTHS = 12;

    /** 時効の年数（基準日から2年で消滅）。 */
    public static final int EXPIRY_YEARS = 2;

    /** 年5日の取得義務の対象になる、1回の付与日数の下限（10日以上）。 */
    public static final BigDecimal FIVE_DAY_TARGET_GRANT = BigDecimal.TEN;

    /** 年5日の日数。 */
    public static final BigDecimal FIVE_DAYS = new BigDecimal("5");

    /** 使わない（static のメソッドだけの道具）。 */
    private PaidLeaveRules() {
    }

    /**
     * 勤務区分の、週所定労働日数を返す（7日 − 所定休日の曜日と法定休日の曜日の種類数）。
     *
     * @param pattern 勤務区分
     * @return 週所定労働日数（0〜7）
     */
    public static int weeklyDays(WorkPattern pattern) {
        Set<DayOfWeek> off = EnumSet.noneOf(DayOfWeek.class);
        off.addAll(pattern.getScheduledOffDays());
        if (pattern.getLegalHolidayDay() != null) {
            off.add(pattern.getLegalHolidayDay());
        }
        return 7 - off.size();
    }

    /**
     * 勤務区分の、週所定労働時間を返す（1日の所定労働時間 × 週所定労働日数）。
     *
     * @param pattern 勤務区分
     * @return 週所定労働時間
     */
    public static Duration weeklyHours(WorkPattern pattern) {
        return pattern.scheduledWorkDuration().multipliedBy(weeklyDays(pattern));
    }

    /**
     * 比例付与の対象か（週所定労働時間が30時間未満で、週所定労働日数が4日以下）。
     *
     * @param weeklyDays  週所定労働日数
     * @param weeklyHours 週所定労働時間
     * @return 対象なら true
     */
    public static boolean isProportional(int weeklyDays, Duration weeklyHours) {
        return weeklyDays <= PROPORTIONAL_DAYS_LIMIT && weeklyHours.compareTo(PROPORTIONAL_HOURS_LIMIT) < 0;
    }

    /**
     * 継続勤務の月数から、表の列（0＝6か月、1＝1年6か月、…、6＝6年6か月以上）を返す。
     *
     * @param serviceMonths 継続勤務の月数（6以上）
     * @return 列の番号（0〜6）
     */
    public static int tier(int serviceMonths) {
        return Math.min((serviceMonths - FIRST_GRANT_MONTHS) / GRANT_INTERVAL_MONTHS, REGULAR.length - 1);
    }

    /**
     * 付与日数を表から引く。週所定労働日数が0なら、付与はない（0）。
     *
     * @param weeklyDays    週所定労働日数
     * @param weeklyHours   週所定労働時間
     * @param serviceMonths 継続勤務の月数（6、18、30、…）
     * @return 付与日数
     */
    public static BigDecimal grantDays(int weeklyDays, Duration weeklyHours, int serviceMonths) {
        if (weeklyDays <= 0) {
            return BigDecimal.ZERO;
        }
        int t = tier(serviceMonths);
        if (isProportional(weeklyDays, weeklyHours)) {
            return BigDecimal.valueOf(PROPORTIONAL[PROPORTIONAL_DAYS_LIMIT - weeklyDays][t]);
        }
        return BigDecimal.valueOf(REGULAR[t]);
    }

    /**
     * n回目（0回目＝最初）の付与の基準日を返す（入社日の6か月後、以後1年ごと）。
     *
     * @param hiredOn 入社日
     * @param n       何回目か（0から）
     * @return 基準日
     */
    public static LocalDate grantDate(LocalDate hiredOn, int n) {
        return carry(hiredOn, hiredOn.plusMonths(serviceMonths(n)));
    }

    /**
     * 応当する日がない月（例：8/31 の6か月後の2月、2/29 の2年後）は、期間がその月の末日に満了するので、
     * 次の期間の始まりを、翌月の1日にそろえる（民法143条2項の考え方。条文は原典では確認していない）。
     *
     * @param origin 起点の日付
     * @param result 起点に月・年を足した日付（日が月末に丸められている）
     * @return 丸められていれば翌日（翌月1日）、そうでなければそのまま
     */
    private static LocalDate carry(LocalDate origin, LocalDate result) {
        return origin.getDayOfMonth() > result.getDayOfMonth() ? result.plusDays(1) : result;
    }

    /**
     * n回目（0回目＝最初）の付与の、継続勤務の月数（6、18、30、…）を返す。
     *
     * @param n 何回目か（0から）
     * @return 継続勤務の月数
     */
    public static int serviceMonths(int n) {
        return FIRST_GRANT_MONTHS + GRANT_INTERVAL_MONTHS * n;
    }

    /**
     * 基準日から時効で消滅する日（2年後。応当日がなければ翌月1日）を返す。この日の前日まで使える。
     *
     * @param grantedOn 基準日
     * @return 消滅する日
     */
    public static LocalDate expiresOn(LocalDate grantedOn) {
        return carry(grantedOn, grantedOn.plusYears(EXPIRY_YEARS));
    }

    /**
     * 年5日の期間（基準日から1年）が終わったあとの最初の日を返す。期限（最後の日）はこの日の前日。
     *
     * @param grantedOn 基準日
     * @return 期間の次の日
     */
    public static LocalDate fiveDayPeriodEnd(LocalDate grantedOn) {
        return carry(grantedOn, grantedOn.plusYears(1));
    }
}
