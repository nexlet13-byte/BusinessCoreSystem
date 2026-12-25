package jp.businesscore.attendance.holiday;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.EnumType;
import jakarta.persistence.Enumerated;
import jakarta.persistence.Id;
import jakarta.persistence.PostLoad;
import jakarta.persistence.PostPersist;
import jakarta.persistence.Table;
import jakarta.persistence.Transient;
import java.time.LocalDate;
import org.springframework.data.domain.Persistable;

/** 会社の休日（日付ごとに1行。祝日・年末年始・法定休日の振り替えなど）。 */
@Entity
@Table(name = "company_holidays")
public class CompanyHoliday implements Persistable<LocalDate> {

    /** 休日の日付（主キー）。 */
    @Id
    @Column(name = "holiday_date")
    private LocalDate holidayDate;

    /** 休日の名前（元日など）。 */
    @Column(nullable = false, length = 50)
    private String name;

    /** 種類。 */
    @Enumerated(EnumType.STRING)
    @Column(nullable = false, length = 20)
    private HolidayKind kind;

    /**
     * まだ保存していない新しい行か（主キーを自分で決めるので、Spring Data に新規かどうかを教える。
     * これがないと、同じ日付の2回目の保存が、エラーにならずに上書きになる）。
     */
    @Transient
    private boolean newEntity = true;

    /** JPA が使う引数なしのコンストラクタ。 */
    protected CompanyHoliday() {
    }

    /**
     * 休日を作る。
     *
     * @param holidayDate 日付
     * @param name        名前
     * @param kind        種類
     */
    public CompanyHoliday(LocalDate holidayDate, String name, HolidayKind kind) {
        this.holidayDate = holidayDate;
        this.name = name;
        this.kind = kind;
    }

    /**
     * 主キー（日付）を返す。
     *
     * @return 日付
     */
    @Override
    public LocalDate getId() {
        return holidayDate;
    }

    /**
     * 新しい行かを返す。
     *
     * @return まだ保存していなければ true
     */
    @Override
    public boolean isNew() {
        return newEntity;
    }

    /** 保存・読み込みのあとは、新しい行ではないことにする。 */
    @PostLoad
    @PostPersist
    void markNotNew() {
        this.newEntity = false;
    }

    /**
     * 日付を返す。
     *
     * @return 日付
     */
    public LocalDate getHolidayDate() {
        return holidayDate;
    }

    /**
     * 名前を返す。
     *
     * @return 名前
     */
    public String getName() {
        return name;
    }

    /**
     * 種類を返す。
     *
     * @return 種類
     */
    public HolidayKind getKind() {
        return kind;
    }
}
