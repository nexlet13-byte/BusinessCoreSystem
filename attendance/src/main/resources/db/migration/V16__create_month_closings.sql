-- J4b-1：月の締めと、締めた時点の確定値。V1〜V15 は適用済みの環境があるので書き換えず、ここで足す。
-- 締めの1行が「1回の締め」。再開しても行は消さず、再開の3列を埋める（履歴＝行そのもの）。再び締めると新しい行になる。
CREATE TABLE month_closings (
    id              BIGSERIAL   PRIMARY KEY,
    -- 締めた月（その月の1日）
    month           DATE        NOT NULL CHECK (EXTRACT(DAY FROM month) = 1),
    closed_at       TIMESTAMPTZ NOT NULL,
    closed_by_id    BIGINT      NOT NULL REFERENCES employees (id),
    -- 締めたときのメモ（任意）
    note            VARCHAR(200),
    -- 再開した日時・人・理由（再開していなければ3つとも NULL）
    reopened_at     TIMESTAMPTZ,
    reopened_by_id  BIGINT REFERENCES employees (id),
    reopen_reason   VARCHAR(200),
    version         BIGINT      NOT NULL DEFAULT 0,
    CONSTRAINT month_closings_reopen_all_or_none CHECK (
        (reopened_at IS NULL AND reopened_by_id IS NULL AND reopen_reason IS NULL)
        OR (reopened_at IS NOT NULL AND reopened_by_id IS NOT NULL AND reopen_reason IS NOT NULL))
);

-- 再開されていない（いま有効な）締めは、月ごとに1つだけ
CREATE UNIQUE INDEX month_closings_one_active_per_month ON month_closings (month) WHERE reopened_at IS NULL;

-- 締めた時点の、社員ごとの月の合計（分）。給与（J5）はこの値を使う。社員の番号・名前も、締めた時点のものを残す。
CREATE TABLE month_closing_totals (
    closing_id       BIGINT   NOT NULL REFERENCES month_closings (id),
    employee_id      BIGINT   NOT NULL REFERENCES employees (id),
    employee_no      VARCHAR(20) NOT NULL,
    employee_name    VARCHAR(100) NOT NULL,
    work_minutes     INTEGER  NOT NULL,
    scheduled        INTEGER  NOT NULL,
    legal_overtime   INTEGER  NOT NULL,
    overtime         INTEGER  NOT NULL,
    over60           INTEGER  NOT NULL,
    night            INTEGER  NOT NULL,
    overtime_night   INTEGER  NOT NULL,
    over60_night     INTEGER  NOT NULL,
    holiday          INTEGER  NOT NULL,
    holiday_night    INTEGER  NOT NULL,
    real_break       INTEGER  NOT NULL,
    auto_deduct      INTEGER  NOT NULL,
    late             INTEGER  NOT NULL,
    early            INTEGER  NOT NULL,
    worked_days      INTEGER  NOT NULL,
    unapproved_days  INTEGER  NOT NULL,
    open_days        INTEGER  NOT NULL,
    -- 36協定の判定（OK / NEAR / CAUTION / VIOLATION。LimitLevel の名前）と理由（改行区切り）
    limit_level      VARCHAR(20) NOT NULL,
    limit_messages   TEXT     NOT NULL,
    PRIMARY KEY (closing_id, employee_id)
);

-- 月の締めのとき、退勤していない記録（退職した社員など）を、管理者が終わらせられるようにする。
-- 修正の履歴は、申請によるもの（request_id あり）に加えて、管理者が直したもの（直した人と理由あり）を持てる。
ALTER TABLE work_session_revisions ALTER COLUMN request_id DROP NOT NULL;
ALTER TABLE work_session_revisions ADD COLUMN revised_by_id BIGINT REFERENCES employees (id);
ALTER TABLE work_session_revisions ADD COLUMN reason VARCHAR(200);
ALTER TABLE work_session_revisions ADD CONSTRAINT work_session_revisions_source CHECK (
    request_id IS NOT NULL OR (revised_by_id IS NOT NULL AND reason IS NOT NULL));
