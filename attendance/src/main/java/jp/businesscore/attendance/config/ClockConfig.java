package jp.businesscore.attendance.config;

import java.time.Clock;
import java.time.ZoneId;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;

/** 現在時刻を得る時計の設定。日本時間で固定し、テストでは差し替えて時刻を固定できる。 */
@Configuration
public class ClockConfig {

    /**
     * 日本時間の時計。
     *
     * @return システムの時計（Asia/Tokyo）
     */
    @Bean
    Clock clock() {
        return Clock.system(ZoneId.of("Asia/Tokyo"));
    }
}
