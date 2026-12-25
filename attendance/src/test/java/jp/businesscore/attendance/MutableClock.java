package jp.businesscore.attendance;

import java.time.Clock;
import java.time.Duration;
import java.time.Instant;
import java.time.ZoneId;
import java.time.ZonedDateTime;
import org.springframework.boot.test.context.TestConfiguration;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Primary;

/** テスト用の、時刻を自由に動かせる時計（日本時間）。 */
public class MutableClock extends Clock {

    /** 日本時間。 */
    static final ZoneId TOKYO = ZoneId.of("Asia/Tokyo");

    /** いまの時刻。 */
    private volatile Instant now = Instant.parse("2026-12-25T00:00:00Z");

    /**
     * 日本時間の日時に合わせる。
     *
     * @param year   年
     * @param month  月
     * @param day    日
     * @param hour   時
     * @param minute 分
     */
    public void set(int year, int month, int day, int hour, int minute) {
        this.now = ZonedDateTime.of(year, month, day, hour, minute, 0, 0, TOKYO).toInstant();
    }

    /**
     * 時刻を進める。
     *
     * @param d 進める長さ
     */
    public void advance(Duration d) {
        this.now = now.plus(d);
    }

    @Override
    public ZoneId getZone() {
        return TOKYO;
    }

    @Override
    public Clock withZone(ZoneId zone) {
        return this;
    }

    @Override
    public Instant instant() {
        return now;
    }

    /** 本物の時計の代わりに、この時計を使う設定。 */
    @TestConfiguration(proxyBeanMethods = false)
    public static class Config {

        /**
         * テスト用の時計。
         *
         * @return 動かせる時計
         */
        @Bean
        @Primary
        MutableClock mutableClock() {
            return new MutableClock();
        }
    }
}
