package jp.businesscore.attendance.closing;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.FetchType;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.JoinColumn;
import jakarta.persistence.ManyToOne;
import jakarta.persistence.Table;
import jakarta.persistence.Version;
import java.time.Instant;
import java.time.LocalDate;
import java.time.YearMonth;
import jp.businesscore.attendance.employee.Employee;

/**
 * 1回の月の締め。再開しても行は消さず、再開の日時・人・理由を埋める（履歴＝行そのもの）。
 * 再開されていない行（{@link #isActive()}）が、その月のいまの締め。
 */
@Entity
@Table(name = "month_closings")
public class MonthClosing {

    /** 主キー。 */
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    /** 締めた月（その月の1日）。 */
    @Column(name = "month", nullable = false)
    private LocalDate month;

    /** 締めた日時。 */
    @Column(name = "closed_at", nullable = false)
    private Instant closedAt;

    /** 締めた管理者。 */
    @ManyToOne(fetch = FetchType.LAZY, optional = false)
    @JoinColumn(name = "closed_by_id", nullable = false)
    private Employee closedBy;

    /** 締めたときのメモ（なくてもよい）。 */
    @Column(name = "note")
    private String note;

    /** 再開した日時（再開していなければ null）。 */
    @Column(name = "reopened_at")
    private Instant reopenedAt;

    /** 再開した管理者（再開していなければ null）。 */
    @ManyToOne(fetch = FetchType.LAZY)
    @JoinColumn(name = "reopened_by_id")
    private Employee reopenedBy;

    /** 再開の理由（再開していなければ null）。 */
    @Column(name = "reopen_reason")
    private String reopenReason;

    /** 同時編集の検出に使う版（楽観ロック）。 */
    @Version
    private long version;

    /** JPA が使う引数なしのコンストラクタ。 */
    protected MonthClosing() {
    }

    /**
     * 月を締める。
     *
     * @param month    締める月
     * @param closedAt 締めた日時
     * @param closedBy 締めた管理者
     * @param note     メモ（なければ null）
     */
    MonthClosing(YearMonth month, Instant closedAt, Employee closedBy, String note) {
        this.month = month.atDay(1);
        this.closedAt = closedAt;
        this.closedBy = closedBy;
        this.note = note;
    }

    /**
     * 締めを再開する（以後、この月の記録・申請を変更できる）。
     *
     * @param by     再開する管理者
     * @param reason 理由
     * @param at     再開する日時
     */
    void reopen(Employee by, String reason, Instant at) {
        this.reopenedBy = by;
        this.reopenReason = reason;
        this.reopenedAt = at;
    }

    /**
     * いま有効な締め（再開されていない）かを返す。
     *
     * @return 有効なら true
     */
    public boolean isActive() {
        return reopenedAt == null;
    }

    /**
     * 主キーを返す。
     *
     * @return 主キー
     */
    public Long getId() {
        return id;
    }

    /**
     * 締めた月を返す。
     *
     * @return 月
     */
    public YearMonth getMonth() {
        return YearMonth.from(month);
    }

    /**
     * 締めた日時を返す。
     *
     * @return 日時
     */
    public Instant getClosedAt() {
        return closedAt;
    }

    /**
     * 締めた管理者を返す。
     *
     * @return 管理者
     */
    public Employee getClosedBy() {
        return closedBy;
    }

    /**
     * メモを返す。
     *
     * @return メモ（なければ null）
     */
    public String getNote() {
        return note;
    }

    /**
     * 再開した日時を返す。
     *
     * @return 日時（再開していなければ null）
     */
    public Instant getReopenedAt() {
        return reopenedAt;
    }

    /**
     * 再開した管理者を返す。
     *
     * @return 管理者（再開していなければ null）
     */
    public Employee getReopenedBy() {
        return reopenedBy;
    }

    /**
     * 再開の理由を返す。
     *
     * @return 理由（再開していなければ null）
     */
    public String getReopenReason() {
        return reopenReason;
    }

    /**
     * 版を返す。
     *
     * @return 版
     */
    public long getVersion() {
        return version;
    }
}
