-- 勤務の記録の修正の履歴。申請が承認されて記録を直すとき、直す前の値を残す（追加なら before は NULL）。
CREATE TABLE work_session_revisions (
    id                BIGSERIAL   PRIMARY KEY,
    session_id        BIGINT      NOT NULL REFERENCES work_sessions (id),
    request_id        BIGINT      NOT NULL REFERENCES requests (id),
    before_clock_in   TIMESTAMPTZ,
    before_clock_out  TIMESTAMPTZ,
    after_clock_in    TIMESTAMPTZ NOT NULL,
    after_clock_out   TIMESTAMPTZ NOT NULL,
    revised_at        TIMESTAMPTZ NOT NULL
);
CREATE INDEX work_session_revisions_session ON work_session_revisions (session_id);
