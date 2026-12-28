package jp.businesscore.attendance.request;

import java.math.BigDecimal;
import java.time.Clock;
import java.time.LocalDate;
import java.time.format.DateTimeFormatter;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.stream.Collectors;
import jp.businesscore.attendance.labor.LaborAgreementService;
import org.springframework.stereotype.Component;

/**
 * 代休と休日労働のひもづけの、画面に出す説明（J4b-3）。申請の一覧でも問い合わせが増えないよう、
 * 表示する申請の分をまとめて読んで作る。
 */
@Component
class CompensatoryNotes {

    /** 日付の表示の形式。 */
    private static final DateTimeFormatter DAY = DateTimeFormatter.ofPattern("yyyy/M/d");

    /** 画面に添える、割増賃金についての注意。 */
    static final String PREMIUM_NOTE = "代休を取っても、休日労働の割増賃金はなくなりません。";

    /** 申請のリポジトリ。 */
    private final RequestRepository requests;

    /** 設定（代休の期限）。 */
    private final LaborAgreementService labor;

    /** 時計。 */
    private final Clock clock;

    /**
     * 作る。
     *
     * @param requests 申請のリポジトリ
     * @param labor    設定（代休の期限）
     * @param clock    時計
     */
    CompensatoryNotes(RequestRepository requests, LaborAgreementService labor, Clock clock) {
        this.requests = requests;
        this.labor = labor;
        this.clock = clock;
    }

    /**
     * 申請ごとの説明を作る。代休と、承認済みで取り消されていない休日労働の申請にだけ作る（ほかは、含めない）。
     *
     * @param rs 表示する申請
     * @return 申請の主キーごとの説明
     */
    Map<Long, String> notesFor(List<AttendanceRequest> rs) {
        Set<Long> workIds = rs.stream().filter(CompensatoryNotes::isLinkableWork).map(AttendanceRequest::getId)
                .collect(Collectors.toSet());
        Set<Long> linkedIds = rs.stream().filter(CompensatoryNotes::isCompensatory)
                .map(AttendanceRequest::getCompensatesRequestId).filter(i -> i != null).collect(Collectors.toSet());
        Map<Long, AttendanceRequest> linked = new HashMap<>();
        if (!linkedIds.isEmpty()) {
            requests.findAllById(linkedIds).forEach(w -> linked.put(w.getId(), w));
        }
        Map<Long, List<AttendanceRequest>> byWork = new HashMap<>();
        int months = 0;
        if (!workIds.isEmpty()) {
            requests.findActiveCompensatories(workIds)
                    .forEach(c -> byWork.computeIfAbsent(c.getCompensatesRequestId(), k -> new java.util.ArrayList<>())
                            .add(c));
            months = labor.current().getCompensatoryDeadlineMonths();
        }
        Map<Long, String> result = new HashMap<>();
        for (AttendanceRequest r : rs) {
            if (isCompensatory(r)) {
                result.put(r.getId(), compensatoryNote(r, linked.get(r.getCompensatesRequestId())));
            } else if (workIds.contains(r.getId())) {
                result.put(r.getId(), workNote(r, byWork.getOrDefault(r.getId(), List.of()), months));
            }
        }
        return result;
    }

    /**
     * 代休の説明（代わりにする休日労働）。
     *
     * @param r    代休の申請
     * @param work 代わりにする休日労働（ひもづけがなければ null）
     * @return 説明
     */
    private String compensatoryNote(AttendanceRequest r, AttendanceRequest work) {
        if (r.getCompensatesRequestId() == null || work == null) {
            return "ひもづけなし（休日労働とのひもづけができる前に出された代休です）。" + PREMIUM_NOTE;
        }
        return "代わりの休日労働：" + OvertimeService.overtimeText(work, clock.getZone()) + "。" + PREMIUM_NOTE;
    }

    /**
     * 休日労働の説明（ひもづいた代休と、あと取れる日数・期限）。
     *
     * @param work   承認済みで取り消されていない休日労働
     * @param comps  ひもづいた、有効な代休
     * @param months 代休の期限（か月。0 は期限なし）
     * @return 説明
     */
    private String workNote(AttendanceRequest work, List<AttendanceRequest> comps, int months) {
        BigDecimal used = comps.stream().map(AttendanceRequest::getLeaveDays).reduce(BigDecimal.ZERO, BigDecimal::add);
        BigDecimal remaining = LeaveService.COMPENSATORY_LIMIT.subtract(used);
        String taken = comps.isEmpty() ? "代休は、まだ申請されていません"
                : comps.stream().map(c -> RequestService.leaveText(c) + "・" + c.getStatus().getLabel())
                        .collect(Collectors.joining("、", "代休：", ""));
        LocalDate deadline = months == 0 ? null : work.getOvertimeDate().plusMonths(months);
        String rest = remaining.signum() == 0 ? "（これ以上は取れません）"
                : "（あと" + remaining.stripTrailingZeros().toPlainString() + "日分"
                        + (deadline == null ? "・期限なし" : "・期限 " + deadline.format(DAY)) + "）";
        return taken + rest + "。" + PREMIUM_NOTE;
    }

    /**
     * 代休の申請か。
     *
     * @param r 申請
     * @return 代休なら true
     */
    private static boolean isCompensatory(AttendanceRequest r) {
        return r.getType() == RequestType.LEAVE && r.getLeaveKind() == LeaveKind.COMPENSATORY;
    }

    /**
     * 代休をひもづけられる状態の休日労働か（承認済みで、取り消されていない）。
     *
     * @param r 申請
     * @return そうなら true
     */
    private static boolean isLinkableWork(AttendanceRequest r) {
        return r.getType() == RequestType.OVERTIME && r.getOvertimeKind() == OvertimeKind.HOLIDAY
                && r.getStatus() == RequestStatus.APPROVED && r.getCancelledById() == null;
    }
}
