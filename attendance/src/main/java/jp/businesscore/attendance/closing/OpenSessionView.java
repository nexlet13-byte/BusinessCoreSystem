package jp.businesscore.attendance.closing;

import java.time.Instant;

/**
 * 退勤していない記録（月の締めの画面で、管理者が退勤を入れる対象）。
 *
 * @param id         記録の主キー
 * @param employeeNo 社員番号
 * @param name       社員の名前
 * @param active     社員が有効か
 * @param clockIn    出勤の時刻
 */
public record OpenSessionView(Long id, String employeeNo, String name, boolean active, Instant clockIn) {
}
