package jp.businesscore.attendance.request;

import java.time.Clock;
import java.util.Set;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/**
 * 確定した申請（休暇・時間外・休日労働）の取消の申請。本人が取消の申請を出し、元の申請と同じ承認ルートで承認される。
 * 最後の段で承認されると、元の申請に取消の申請の主キーが入り、元の申請は有効でなくなる（{@link RequestService}）。
 */
@Service
@Transactional
public class CancelService {

    /** 申請のリポジトリ。 */
    private final RequestRepository requests;

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 申請のサービス（提出の後半を使う）。 */
    private final RequestService requestService;

    /** 時計。 */
    private final Clock clock;

    /**
     * サービスを作る。
     *
     * @param requests       申請のリポジトリ
     * @param employees      社員のリポジトリ
     * @param requestService 申請のサービス
     * @param clock          時計
     */
    public CancelService(RequestRepository requests, EmployeeRepository employees, RequestService requestService,
                         Clock clock) {
        this.requests = requests;
        this.employees = employees;
        this.requestService = requestService;
        this.clock = clock;
    }

    /**
     * 確定した申請の取消を申請する（元の申請と同じ承認ルート）。
     *
     * @param employeeNo 申請者の社員番号（元の申請の本人）
     * @param targetId   取り消す申請（休暇か時間外・休日労働）の主キー
     * @param reason     理由
     * @return 取消の申請の主キー
     * @throws BusinessRuleException 本人の確定した申請でないとき、すでに取り消されているとき、申請中の取消があるとき
     */
    public Long submit(String employeeNo, Long targetId, String reason) {
        Employee applicant = employees.findByEmployeeNo(employeeNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません: " + employeeNo));
        // 取消の確定・同じ申請への別の取消の提出と競合しないよう、元の申請の行をロックして読む
        AttendanceRequest target = targetId == null ? null : requests.findByIdForUpdate(targetId).orElse(null);
        // 他人の申請・取り消せない種類の申請は、存在しないのと同じ応答にする
        if (target == null || target.getType().cancelType() == null
                || !target.getEmployee().getId().equals(applicant.getId())) {
            throw new BusinessRuleException("取り消す申請が見つかりません。");
        }
        if (target.getStatus() != RequestStatus.APPROVED) {
            throw new BusinessRuleException("取り消せるのは、承認済みの申請だけです。申請中の申請は取り下げてください。");
        }
        if (target.getCancelledById() != null) {
            throw new BusinessRuleException("この申請は、すでに取り消されています。");
        }
        if (!requests.findPendingCancelTargetIds(Set.of(targetId)).isEmpty()) {
            throw new BusinessRuleException("この申請には、申請中の取消があります。");
        }
        if (target.getType() == RequestType.OVERTIME && requests.sumActiveCompensatoryDays(targetId).signum() > 0) {
            throw new BusinessRuleException("この休日労働には、有効な代休（申請中を含む）がひもづいています。先に代休を取り消すか、取り下げてください。");
        }
        String text = RequestService.requireText(reason, "理由");
        return requestService.submitNew(AttendanceRequest.cancel(applicant, target, text, clock.instant()), applicant);
    }
}
