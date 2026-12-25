package jp.businesscore.attendance;

import java.util.UUID;

/** テストで使う小さな補助。テスト全体で DB を共有するので、社員番号などが重ならないようにする。 */
final class TestSupport {

    /** 補助クラスなので、インスタンスは作らない。 */
    private TestSupport() {
    }

    /**
     * 重ならない社員番号を作る。
     *
     * @return 例 {@code T-1a2b3c4d5e}（20文字以内）
     */
    static String uniqueEmployeeNo() {
        return "T-" + UUID.randomUUID().toString().replace("-", "").substring(0, 10);
    }

    /**
     * 重ならない名前を作る。
     *
     * @param prefix 接頭辞
     * @return 例 {@code 区分-1a2b3c4d}
     */
    static String uniqueName(String prefix) {
        return prefix + "-" + UUID.randomUUID().toString().substring(0, 8);
    }
}
