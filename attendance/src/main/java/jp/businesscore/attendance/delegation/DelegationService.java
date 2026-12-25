package jp.businesscore.attendance.delegation;

import java.time.Clock;
import java.time.LocalDate;
import java.time.temporal.ChronoUnit;
import java.util.List;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.DbConstraints;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.request.ApproverResolver;
import org.springframework.dao.CannotAcquireLockException;
import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/**
 * 代理人の登録と取消。登録できるのは、承認者本人か管理者（他人の分も）。
 *
 * <p>代理人は、期間（日本時間の日付、両端を含む）のあいだ、本来の承認者の代わりに承認・差戻しできる。
 * 代理人の代理人（連鎖）は認めない。実際の判定は {@link ApproverResolver}。
 */
@Service
@Transactional
public class DelegationService {

    /** 1回の登録の期間の上限（日数。初期値）。 */
    public static final int MAX_DAYS = 90;

    /** 代理人の登録のリポジトリ。 */
    private final ApprovalDelegationRepository delegations;

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 時計。 */
    private final Clock clock;

    /**
     * サービスを作る。
     *
     * @param delegations 代理人の登録のリポジトリ
     * @param employees   社員のリポジトリ
     * @param clock       時計
     */
    public DelegationService(ApprovalDelegationRepository delegations, EmployeeRepository employees, Clock clock) {
        this.delegations = delegations;
        this.employees = employees;
        this.clock = clock;
    }

    /**
     * 代理人を登録する。
     *
     * @param actingNo    操作する社員の社員番号（本人または管理者）
     * @param delegatorId 代わってもらう人の主キー
     * @param delegateId  代理人の主キー
     * @param start       期間の最初の日
     * @param end         期間の最後の日
     * @return 登録した内容
     * @throws BusinessRuleException 権限・期間・代理人の資格が規則に反するとき
     */
    public ApprovalDelegation register(String actingNo, Long delegatorId, Long delegateId, LocalDate start,
                                       LocalDate end) {
        Employee actor = actor(actingNo);
        if (delegatorId == null || delegateId == null) {
            throw new BusinessRuleException("承認者と代理人を選んでください。");
        }
        Employee delegator = employees.findById(delegatorId)
                .orElseThrow(() -> new BusinessRuleException("承認者が見つかりません。"));
        if (!actor.getId().equals(delegator.getId()) && actor.getRole() != Role.ADMIN) {
            throw new BusinessRuleException("代理人を登録できるのは、承認者本人か管理者だけです。");
        }
        if (!ApproverResolver.isApprover(delegator)) {
            throw new BusinessRuleException("代理人を立てられるのは、有効な承認者か管理者だけです。");
        }
        Employee delegate = employees.findById(delegateId)
                .orElseThrow(() -> new BusinessRuleException("代理人が見つかりません。"));
        if (delegate.getId().equals(delegator.getId())) {
            throw new BusinessRuleException("本人を代理人にはできません。");
        }
        if (!ApproverResolver.isApprover(delegate)) {
            throw new BusinessRuleException("代理人にできるのは、有効な承認者か管理者だけです。");
        }
        validatePeriod(start, end);
        if (delegations.existsOverlapping(delegator.getId(), delegate.getId(), start, end)) {
            throw new BusinessRuleException("同じ代理人の、期間が重なる登録があります。");
        }
        try {
            return delegations.saveAndFlush(
                    new ApprovalDelegation(delegator, delegate, start, end, actor, clock.instant()));
        } catch (DataIntegrityViolationException e) {
            if (DbConstraints.violated(e, DbConstraints.DELEGATION_OVERLAP)) {
                throw new BusinessRuleException("同じ代理人の、期間が重なる登録があります。");
            }
            throw e;
        } catch (CannotAcquireLockException e) {
            // 重なる登録を同時に入れると、排他制約の待ち合わせでデッドロックになることがある（片方が選ばれて失敗する）
            throw new BusinessRuleException("同じ代理人の登録が同時に行われました。画面を開き直してください。");
        }
    }

    /**
     * 登録を取り消す（本人または管理者）。
     *
     * @param actingNo 操作する社員の社員番号
     * @param id       登録の主キー
     * @throws BusinessRuleException 権限がないとき、すでに取り消されているとき
     */
    public void revoke(String actingNo, Long id) {
        Employee actor = actor(actingNo);
        ApprovalDelegation d = delegations.findById(id)
                .orElseThrow(() -> new NotFoundException("代理人の登録 " + id));
        if (!actor.getId().equals(d.getDelegator().getId()) && actor.getRole() != Role.ADMIN) {
            throw new BusinessRuleException("取り消せるのは、承認者本人か管理者だけです。");
        }
        if (d.getRevokedAt() != null) {
            throw new BusinessRuleException("すでに取り消されています。");
        }
        d.revoke(clock.instant());
    }

    /**
     * 操作する社員から見える、まだ終わっていない登録を返す。管理者は全件、ほかは自分が承認者の分と、自分が代理人の分。
     *
     * @param actingNo 社員番号
     * @return 登録の一覧（期間の早い順）
     */
    @Transactional(readOnly = true)
    public List<ApprovalDelegation> findOpenFor(String actingNo) {
        Employee actor = actor(actingNo);
        List<ApprovalDelegation> open = delegations.findOpen(today());
        if (actor.getRole() == Role.ADMIN) {
            return open;
        }
        return open.stream().filter(d -> d.getDelegator().getId().equals(actor.getId())
                || d.getDelegate().getId().equals(actor.getId())).toList();
    }

    /**
     * 期間を検査する。
     *
     * @param start 最初の日
     * @param end   最後の日
     * @throws BusinessRuleException 期間が規則に反するとき
     */
    private void validatePeriod(LocalDate start, LocalDate end) {
        if (start == null || end == null) {
            throw new BusinessRuleException("期間の開始日と終了日を入力してください。");
        }
        if (end.isBefore(start)) {
            throw new BusinessRuleException("終了日は開始日以後にしてください。");
        }
        if (end.isBefore(today())) {
            throw new BusinessRuleException("終わっている期間は登録できません。");
        }
        if (ChronoUnit.DAYS.between(start, end) + 1 > MAX_DAYS) {
            throw new BusinessRuleException("1回の登録は、" + MAX_DAYS + "日までです。");
        }
    }

    /**
     * 今日（日本時間）を返す。
     *
     * @return 今日
     */
    private LocalDate today() {
        return LocalDate.now(clock);
    }

    /**
     * 操作する社員を読む。
     *
     * @param employeeNo 社員番号
     * @return 社員
     */
    private Employee actor(String employeeNo) {
        return employees.findByEmployeeNo(employeeNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません: " + employeeNo));
    }
}
