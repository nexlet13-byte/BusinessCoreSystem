package jp.businesscore.attendance.summary;

import java.time.Instant;

/**
 * 退勤まで済んだ、1組の出勤・退勤。
 *
 * @param in  出勤の時刻
 * @param out 退勤の時刻（出勤より後）
 */
public record Interval(Instant in, Instant out) {

    /** 検査：退勤は出勤より後。 */
    public Interval {
        if (!out.isAfter(in)) {
            throw new IllegalArgumentException("退勤は出勤より後の時刻にしてください");
        }
    }
}
