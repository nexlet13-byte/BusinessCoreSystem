package jp.businesscore.attendance;

import org.springframework.boot.test.context.TestConfiguration;
import org.springframework.boot.testcontainers.service.connection.ServiceConnection;
import org.springframework.context.annotation.Bean;
import org.testcontainers.containers.PostgreSQLContainer;

/**
 * テスト用の PostgreSQL（Testcontainers）。本番と同じ種類の DB で、Flyway のマイグレーションも通す。
 *
 * <p>コンテナはテスト全体で1つを使い回す（Spring のコンテキストが変わっても起動し直さない）。
 */
@TestConfiguration(proxyBeanMethods = false)
public class PostgresTestConfig {

    /** 全テストで共有する PostgreSQL のコンテナ。JVM の終了時に Testcontainers が片付ける。 */
    private static final PostgreSQLContainer<?> POSTGRES = new PostgreSQLContainer<>("postgres:16-alpine");

    static {
        POSTGRES.start();
    }

    /**
     * 共有している PostgreSQL のコンテナを返す（Spring を使わないテストが、別のデータベースを作るのに使う）。
     *
     * @return コンテナ
     */
    static PostgreSQLContainer<?> container() {
        return POSTGRES;
    }

    /**
     * Spring Boot が接続先を自動で設定するコンテナ。
     *
     * @return PostgreSQL のコンテナ
     */
    @Bean
    @ServiceConnection
    PostgreSQLContainer<?> postgres() {
        return POSTGRES;
    }
}
