package jp.businesscore.attendance.request;

import java.util.List;

/**
 * 画面に出す申請（日本時間に直した文字列で持つ。トランザクションの外で、遅延読み込みなしに使える）。
 *
 * @param id             主キー
 * @param version        楽観ロックの版（承認・差戻しのフォームに持たせる）
 * @param type           種類
 * @param status         状態
 * @param applicantNo    申請者の社員番号
 * @param applicantName  申請者の氏名
 * @param reason         理由
 * @param summary        内容の要約（一覧用）
 * @param currentRecord  いまの記録（修正の対象。追加なら null。確定したあとは、直す前の記録）
 * @param currentRecordLabel 上の記録の見出し（「いまの記録」または「直す前の記録」）
 * @param proposed       希望の内容
 * @param createdAt      申請した日時
 * @param currentStep    承認待ちの段の番号（申請中でなければ null）
 * @param currentStepLabel 承認待ちの段の説明（例：「1次：直属の上長」）
 * @param canDecide      見ている人が、いま承認・差戻しできるか
 * @param canWithdraw    見ている人が、取り下げられるか
 * @param viewerCapacity 見ている人が承認・差戻しできるときの資格の表示（本来の承認者なら null。「代理（○○さんの代わり）」「代行」）
 * @param targetRequestId 取消の申請が取り消す、元の申請（休暇・時間外・休日労働）の主キー（取消の申請でなければ null）
 * @param targetSummary  元の申請の内容（取消の申請でなければ null）
 * @param cancelled      休暇・時間外・休日労働が取り消されているか
 * @param canCancel      見ている人が、この申請の取消を申請できるか
 * @param steps          承認ルートの各段
 * @param events         履歴（一覧では空）
 * @param punchCheck     時間外・休日労働の申請と打刻の照合の表示（詳細の画面だけ。出さないときは null）
 * @param compensatoryNote 代休と休日労働のひもづけの説明（代休と、承認済みで取り消されていない休日労働だけ。ほかは null）
 */
public record RequestView(Long id, long version, RequestType type, RequestStatus status, String applicantNo,
                          String applicantName, String reason, String summary, String currentRecord,
                          String currentRecordLabel, String proposed,
                          String createdAt, Integer currentStep, String currentStepLabel, boolean canDecide,
                          boolean canWithdraw, String viewerCapacity, Long targetRequestId, String targetSummary,
                          boolean cancelled, boolean canCancel, List<StepView> steps,
                          List<EventView> events, String punchCheck, String compensatoryNote) {

    /**
     * 承認ルートの1段の表示。
     *
     * @param stepNo     段の番号
     * @param resolver   承認者の決め方の名前
     * @param status     状態
     * @param statusLabel 状態の表示（終わった申請の未処理の段は「未処理」）
     * @param decidedBy  承認・差戻しした人の氏名（まだなら null）
     * @param decidedAt  日時（まだなら null）
     * @param comment    コメント（なければ null）
     * @param capacity   承認・差戻しした人の資格の表示（本来の承認者なら null）
     */
    public record StepView(int stepNo, String resolver, StepStatus status, String statusLabel, String decidedBy,
                           String decidedAt, String comment, String capacity) {
    }

    /**
     * 履歴の1行の表示。
     *
     * @param action  操作の名前
     * @param stepNo  段の番号（なければ null）
     * @param actor   操作した人の氏名（システムなら「システム」）
     * @param at      日時
     * @param comment コメント（なければ null）
     * @param capacity 操作した人の資格の表示（本来の承認者・資格のない操作なら null）
     */
    public record EventView(String action, Integer stepNo, String actor, String at, String comment, String capacity) {
    }
}
