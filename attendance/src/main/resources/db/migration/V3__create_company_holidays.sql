-- 会社の休日（祝日・年末年始などの所定休日、法定休日の振り替えなど）。1日に1行。
CREATE TABLE company_holidays (
    holiday_date DATE        PRIMARY KEY,
    name         VARCHAR(50) NOT NULL,
    -- SCHEDULED（所定休日）/ LEGAL（法定休日）
    kind         VARCHAR(20) NOT NULL CHECK (kind IN ('SCHEDULED', 'LEGAL'))
);
