package jp.businesscore.attendance.delegation;

import java.time.LocalDate;
import java.util.List;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

/** 代理人の登録のリポジトリ。 */
public interface ApprovalDelegationRepository extends JpaRepository<ApprovalDelegation, Long> {

    /**
     * 指定の日に有効な（取り消されておらず、期間に入っている）登録を、全件返す。代理人・承認者も一緒に読む。
     *
     * @param day 日付
     * @return 登録の一覧
     */
    @Query("select d from ApprovalDelegation d join fetch d.delegator join fetch d.delegate "
            + "where d.revokedAt is null and d.startDate <= :day and d.endDate >= :day")
    List<ApprovalDelegation> findEffectiveOn(@Param("day") LocalDate day);

    /**
     * まだ終わっていない（取り消されておらず、最後の日が今日以降の）登録を、全件返す。
     *
     * @param day 今日
     * @return 登録の一覧（期間の早い順）
     */
    @Query("select d from ApprovalDelegation d join fetch d.delegator join fetch d.delegate "
            + "join fetch d.createdBy "
            + "where d.revokedAt is null and d.endDate >= :day order by d.startDate, d.id")
    List<ApprovalDelegation> findOpen(@Param("day") LocalDate day);

    /**
     * 同じ組み合わせで、期間が重なる（取り消されていない）登録があるかを返す。
     *
     * @param delegatorId 代わってもらう人
     * @param delegateId  代理人
     * @param start       期間の最初の日
     * @param end         期間の最後の日
     * @return あれば true
     */
    @Query("select count(d) > 0 from ApprovalDelegation d where d.revokedAt is null "
            + "and d.delegator.id = :delegatorId and d.delegate.id = :delegateId "
            + "and d.startDate <= :end and d.endDate >= :start")
    boolean existsOverlapping(@Param("delegatorId") Long delegatorId, @Param("delegateId") Long delegateId,
                              @Param("start") LocalDate start, @Param("end") LocalDate end);
}
