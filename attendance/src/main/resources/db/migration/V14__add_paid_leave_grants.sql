-- J3d：年次有給休暇の付与の記録と、社員の入社日。V1〜V13 は適用済みの環境があるので書き換えず、ここで足す。

-- 1) 入社日（雇入れの日）。付与の基準になる。登録されていない社員は、有給の管理（残日数の検査）の対象にしない。
ALTER TABLE employees ADD COLUMN hired_on DATE;

-- 2) 付与の記録。管理者が付与の候補を確認して実行した行（AUTO）と、日付・日数を指定して付けた行（MANUAL）。
--    削除はしない（年次有給休暇管理簿として、付与した期間と、満了後3年間は保存が要る）。取り消すときは revoked_at を入れる。
CREATE TABLE paid_leave_grants (
    id             BIGSERIAL PRIMARY KEY,
    employee_id    BIGINT        NOT NULL REFERENCES employees (id),
    -- 基準日（付与した日）
    granted_on     DATE          NOT NULL,
    -- 付与した日数（0.5日単位）
    days           NUMERIC(4, 1) NOT NULL CHECK (days > 0 AND days <= 40 AND days = trunc(days * 2) / 2),
    -- 時効で消滅する日（基準日の2年後。この日の前日まで使える）。2年後に応当する日がない（2/29）ときは、翌月の1日
    expires_on     DATE GENERATED ALWAYS AS (
        (granted_on::timestamp + INTERVAL '2 years')::date
        + CASE WHEN EXTRACT(MONTH FROM granted_on) = 2 AND EXTRACT(DAY FROM granted_on) = 29 THEN 1 ELSE 0 END
    ) STORED,
    -- AUTO = 法定の表から自動計算した日数を確認して付与 / MANUAL = 管理者が日付・日数を指定
    kind           VARCHAR(10)   NOT NULL CHECK (kind IN ('AUTO', 'MANUAL')),
    -- AUTO のときの継続勤務の月数（6, 18, 30, ...）。MANUAL では持たない
    service_months INTEGER CHECK (service_months IS NULL OR service_months >= 6),
    note           VARCHAR(200),
    created_by_id  BIGINT        NOT NULL REFERENCES employees (id),
    created_at     TIMESTAMPTZ   NOT NULL,
    revoked_at     TIMESTAMPTZ,
    revoked_by_id  BIGINT REFERENCES employees (id),
    version        BIGINT        NOT NULL DEFAULT 0,
    -- AUTO は継続勤務の月数を必ず持ち、MANUAL は理由（note）を必ず持つ
    CONSTRAINT paid_leave_grants_kind_fields CHECK (
        (kind = 'AUTO' AND service_months IS NOT NULL)
        OR (kind = 'MANUAL' AND service_months IS NULL AND note IS NOT NULL AND length(btrim(note)) > 0)),
    -- 取消は、取消した日時と取消した人がそろっている
    CONSTRAINT paid_leave_grants_revoked CHECK ((revoked_at IS NULL) = (revoked_by_id IS NULL))
);

-- 同じ社員の同じ基準日に、有効な付与は1つだけ（二重の付与を DB が拒否する）。取り消した行は重なってよい。
CREATE UNIQUE INDEX paid_leave_grants_one_active ON paid_leave_grants (employee_id, granted_on)
    WHERE revoked_at IS NULL;

-- 社員ごとの付与の一覧に合う索引。
CREATE INDEX paid_leave_grants_employee ON paid_leave_grants (employee_id, granted_on);

-- 3) 年次有給休暇の残日数・年5日の集計で引く、有効な年次有給休暇の索引。
CREATE INDEX requests_paid_leave ON requests (employee_id, leave_start)
    WHERE type = 'LEAVE' AND leave_kind = 'PAID' AND cancelled_by_id IS NULL;
