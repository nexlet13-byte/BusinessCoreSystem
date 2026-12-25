package jp.businesscore.attendance;

import org.springframework.boot.SpringApplication;
import org.springframework.boot.autoconfigure.SpringBootApplication;

/**
 * 勤怠管理システムの起動クラス。
 *
 * <p>基幹業務システムとは別のアプリで、データベースも共有しない。設計は docs/design/11-attendance.md。
 */
@SpringBootApplication
public class AttendanceApplication {

    /**
     * アプリを起動する。
     *
     * @param args コマンドライン引数
     */
    public static void main(String[] args) {
        SpringApplication.run(AttendanceApplication.class, args);
    }
}
