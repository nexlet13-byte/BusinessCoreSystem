package jp.businesscore.attendance.summary;

import java.util.List;

/**
 * 1か月の36協定の判定。
 *
 * @param level    いちばん重い判定
 * @param messages 理由（日本語の文。問題がなければ空）
 */
public record LimitResult(LimitLevel level, List<String> messages) {

    /** 検査：理由の一覧は変えられないようにする。 */
    public LimitResult {
        messages = List.copyOf(messages);
    }
}
