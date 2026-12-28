-- J5a：簡易な給与計算（設定・計算・確定）。V17 までは適用済みの環境があるので書き換えず、ここで足す。
-- 率・税額表の値は「サンプルの初期値」で、年度ごとの改定は管理者が設定で変える（確認できていないものは設計書に書く）。

-- 0) 月の締めの確定値に、給与の計算に使う値を足す（締めたあとに勤務区分・会社の休日を変えても、給与が変わらないようにする）。
-- NULL は、V18 より前に締めた月（給与を計算するには、月の締めを再開して締め直す）。
--   shifted_scheduled：週40時間を超えた分として時間外に移った、所定内の分（月給に含まれているので、二重に払わない）
--   scheduled_days：所定労働日数、absence_days：承認済みの欠勤の日数、compensatory_days：承認済みの代休の日数
ALTER TABLE month_closing_totals
    ADD COLUMN shifted_scheduled INTEGER CHECK (shifted_scheduled >= 0),
    ADD COLUMN scheduled_days INTEGER CHECK (scheduled_days >= 0),
    ADD COLUMN absence_days NUMERIC(5, 1) CHECK (absence_days >= 0),
    ADD COLUMN compensatory_days NUMERIC(5, 1) CHECK (compensatory_days >= 0);

-- 1) 会社の給与の設定（1行だけ。主キーは常に 1）。率は 0〜1 の小数（例：0.05 は 5%）。
CREATE TABLE payroll_settings (
    id                          SMALLINT      PRIMARY KEY CHECK (id = 1),
    -- 月平均所定労働時間（時間単価の分母）
    avg_monthly_hours           NUMERIC(5, 1) NOT NULL DEFAULT 160 CHECK (avg_monthly_hours >= 1 AND avg_monthly_hours <= 300),
    -- 本人負担率（社会保険料の対象額に掛ける）
    health_employee_rate        NUMERIC(6, 5) NOT NULL DEFAULT 0.05000 CHECK (health_employee_rate BETWEEN 0 AND 1),
    pension_employee_rate       NUMERIC(6, 5) NOT NULL DEFAULT 0.09150 CHECK (pension_employee_rate BETWEEN 0 AND 1),
    employment_employee_rate    NUMERIC(6, 5) NOT NULL DEFAULT 0.00500 CHECK (employment_employee_rate BETWEEN 0 AND 1),
    -- 会社負担率
    health_employer_rate        NUMERIC(6, 5) NOT NULL DEFAULT 0.05000 CHECK (health_employer_rate BETWEEN 0 AND 1),
    pension_employer_rate       NUMERIC(6, 5) NOT NULL DEFAULT 0.09150 CHECK (pension_employer_rate BETWEEN 0 AND 1),
    employment_employer_rate    NUMERIC(6, 5) NOT NULL DEFAULT 0.00850 CHECK (employment_employer_rate BETWEEN 0 AND 1),
    workers_comp_rate           NUMERIC(6, 5) NOT NULL DEFAULT 0.00300 CHECK (workers_comp_rate BETWEEN 0 AND 1),
    -- 通勤手当の非課税の上限（月額・円）
    commute_nontaxable_limit    INTEGER       NOT NULL DEFAULT 150000 CHECK (commute_nontaxable_limit >= 0),
    -- 代休の日を有給にするか（false なら、欠勤と同じ式で控除する）
    compensatory_paid           BOOLEAN       NOT NULL DEFAULT TRUE,
    updated_at                  TIMESTAMPTZ   NOT NULL,
    -- 最後に変更した管理者（初期の行は NULL）
    updated_by_id               BIGINT REFERENCES employees (id),
    version                     BIGINT        NOT NULL DEFAULT 0
);
INSERT INTO payroll_settings (id, updated_at, version) VALUES (1, now(), 0);

-- 2) 源泉所得税のサンプルの区間表（課税対象額が lower_bound 以上で、次の区間の下限より小さいとき、tax を引く）。実際の税額表ではない。
CREATE TABLE payroll_tax_brackets (
    lower_bound INTEGER PRIMARY KEY CHECK (lower_bound >= 0),
    tax         INTEGER NOT NULL CHECK (tax >= 0)
);
INSERT INTO payroll_tax_brackets (lower_bound, tax) VALUES
    (0, 0), (88000, 130), (110000, 1400), (150000, 3500), (200000, 5500), (250000, 8500),
    (300000, 11600), (400000, 20000), (500000, 34000), (700000, 63000);

-- 3) 社員ごとの給与の設定（円。月給・固定手当・通勤手当・住民税の月額）。
CREATE TABLE employee_payroll_profiles (
    employee_id      BIGINT      PRIMARY KEY REFERENCES employees (id),
    base_salary      INTEGER     NOT NULL CHECK (base_salary >= 0),
    fixed_allowance  INTEGER     NOT NULL CHECK (fixed_allowance >= 0),
    commute_allowance INTEGER    NOT NULL CHECK (commute_allowance >= 0),
    resident_tax     INTEGER     NOT NULL CHECK (resident_tax >= 0),
    updated_at       TIMESTAMPTZ NOT NULL,
    updated_by_id    BIGINT      NOT NULL REFERENCES employees (id),
    version          BIGINT      NOT NULL DEFAULT 0
);

-- 4) 給与計算の1回。同じ締めには1つだけ（下書きは再計算で置き換え、確定したものは取り消さない）。
CREATE TABLE payroll_runs (
    id              BIGSERIAL   PRIMARY KEY,
    closing_id      BIGINT      NOT NULL UNIQUE REFERENCES month_closings (id),
    -- 対象の月（その月の1日）
    month           DATE        NOT NULL CHECK (EXTRACT(DAY FROM month) = 1),
    status          VARCHAR(10) NOT NULL CHECK (status IN ('DRAFT', 'CONFIRMED')),
    calculated_at   TIMESTAMPTZ NOT NULL,
    calculated_by_id BIGINT     NOT NULL REFERENCES employees (id),
    confirmed_at    TIMESTAMPTZ,
    confirmed_by_id BIGINT REFERENCES employees (id),
    -- 支給日（確定のときに入力）
    payment_date    DATE,
    version         BIGINT      NOT NULL DEFAULT 0,
    CONSTRAINT payroll_runs_confirmed_fields CHECK (
        (status = 'DRAFT' AND confirmed_at IS NULL AND confirmed_by_id IS NULL AND payment_date IS NULL)
        OR (status = 'CONFIRMED' AND confirmed_at IS NOT NULL AND confirmed_by_id IS NOT NULL AND payment_date IS NOT NULL))
);

-- 5) 社員ごとの結果。計算した時点の数字をそのまま保存する（あとで設定を変えても、確定した明細は変わらない）。
CREATE TABLE payroll_slips (
    run_id                BIGINT       NOT NULL REFERENCES payroll_runs (id),
    employee_id           BIGINT       NOT NULL REFERENCES employees (id),
    employee_no           VARCHAR(20)  NOT NULL,
    employee_name         VARCHAR(100) NOT NULL,
    base_salary           INTEGER      NOT NULL,
    fixed_allowance       INTEGER      NOT NULL,
    commute_allowance     INTEGER      NOT NULL,
    -- 時間単価（円。基本給＋固定手当を月平均所定労働時間で割った値。表示用）
    hourly_rate           NUMERIC(12, 2) NOT NULL,
    -- 計算に使った分・日数
    legal_overtime_min    INTEGER      NOT NULL,
    overtime_min          INTEGER      NOT NULL,
    over60_min            INTEGER      NOT NULL,
    holiday_min           INTEGER      NOT NULL,
    night_min             INTEGER      NOT NULL,
    late_early_min        INTEGER      NOT NULL,
    -- 週40時間超で、所定内から時間外に移った分（分）と、月給に含まれるため差し引く額
    shifted_scheduled_min INTEGER      NOT NULL,
    scheduled_days        INTEGER      NOT NULL,
    absence_days          NUMERIC(4, 1) NOT NULL,
    compensatory_days     NUMERIC(4, 1) NOT NULL,
    -- 支給
    legal_overtime_pay    INTEGER      NOT NULL,
    overtime_pay          INTEGER      NOT NULL,
    over60_pay            INTEGER      NOT NULL,
    holiday_pay           INTEGER      NOT NULL,
    night_pay             INTEGER      NOT NULL,
    absence_deduction     INTEGER      NOT NULL,
    late_early_deduction  INTEGER      NOT NULL,
    shifted_offset        INTEGER      NOT NULL,
    gross_pay             INTEGER      NOT NULL CHECK (gross_pay >= 0),
    -- 控除（本人）
    health_employee       INTEGER      NOT NULL,
    pension_employee      INTEGER      NOT NULL,
    employment_employee   INTEGER      NOT NULL,
    taxable_amount        INTEGER      NOT NULL,
    withholding_tax       INTEGER      NOT NULL,
    resident_tax          INTEGER      NOT NULL,
    net_pay               INTEGER      NOT NULL CHECK (net_pay >= 0),
    -- 会社負担
    health_employer       INTEGER      NOT NULL,
    pension_employer      INTEGER      NOT NULL,
    employment_employer   INTEGER      NOT NULL,
    workers_comp_employer INTEGER      NOT NULL,
    -- 新規の行かを、保存のときに読み直さずに判定するための版（明細は書き換えない）
    row_version           BIGINT       NOT NULL DEFAULT 0,
    PRIMARY KEY (run_id, employee_id)
);
