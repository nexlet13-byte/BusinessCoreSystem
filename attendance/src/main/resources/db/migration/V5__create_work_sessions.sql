-- 勤務の記録（出勤・退勤の1組＝1行）。1日に複数組を持てる。clock_out が NULL の行は「勤務中」。
CREATE TABLE work_sessions (
    id          BIGSERIAL   PRIMARY KEY,
    employee_id BIGINT      NOT NULL REFERENCES employees (id),
    -- 出勤した日（日本時間）。日をまたぐ勤務も、出勤した日の勤務として数える。
    work_date   DATE        NOT NULL,
    clock_in    TIMESTAMPTZ NOT NULL,
    clock_out   TIMESTAMPTZ,
    -- 楽観ロック（同じ記録を同時に退勤させない）
    version     BIGINT      NOT NULL DEFAULT 0,
    -- 退勤は出勤より後（同じ時刻も不可）
    CONSTRAINT work_sessions_out_after_in CHECK (clock_out IS NULL OR clock_out > clock_in)
);

-- 退勤していない行は、社員ごとに最大1つ。二重押し・同時のリクエストでも、データベースが2つ目を拒否する。
CREATE UNIQUE INDEX work_sessions_one_open_per_employee ON work_sessions (employee_id) WHERE clock_out IS NULL;

-- 当日・当月の一覧用
CREATE INDEX work_sessions_employee_date ON work_sessions (employee_id, work_date);
