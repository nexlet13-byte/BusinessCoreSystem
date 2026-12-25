package jp.businesscore.attendance.holiday;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.EnumType;
import jakarta.persistence.Enumerated;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import java.time.LocalDate;

/** 会社の休日（日付ごとに1行。祝日・年末年始・法定休日の振り替えなど）。 */
@Entity
@Table(name = "company_holidays")
public class CompanyHoliday {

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
