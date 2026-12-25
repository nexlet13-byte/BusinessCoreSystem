-- 申請（J3a は「打刻の修正」だけ。休暇・時間外は J3c で同じ表に足す）。
CREATE TABLE requests (
    id                BIGSERIAL    PRIMARY KEY,
    -- 申請の種類（J3c で値を増やす）
    type              VARCHAR(30)  NOT NULL CHECK (type IN ('PUNCH_CORRECTION')),
    -- 申請した社員
    employee_id       BIGINT       NOT NULL REFERENCES employees (id),
    -- 申請中 / 承認済み / 差戻し / 取下げ
    status            VARCHAR(20)  NOT NULL CHECK (status IN ('PENDING', 'APPROVED', 'REJECTED', 'WITHDRAWN')),
    -- 承認待ちの段の番号（申請中のときだけ持つ）
    current_step      INT,
    reason            VARCHAR(200) NOT NULL,
    -- 修正の対象の勤務の記録（打刻漏れの追加なら NULL）
    target_session_id BIGINT       REFERENCES work_sessions (id),
    -- 希望の出勤・退勤の時刻
    proposed_clock_in  TIMESTAMPTZ,
    proposed_clock_out TIMESTAMPTZ,
    created_at        TIMESTAMPTZ  NOT NULL,
    -- 楽観ロック（同じ申請を同時に承認・取下げしない）
    version           BIGINT       NOT NULL DEFAULT 0,
    CONSTRAINT requests_correction_times CHECK (type <> 'PUNCH_CORRECTION'
        OR (proposed_clock_in IS NOT NULL AND proposed_clock_out IS NOT NULL AND proposed_clock_out > proposed_clock_in)),
    CONSTRAINT requests_current_step_only_when_pending CHECK ((status = 'PENDING') = (current_step IS NOT NULL))
);

-- 同じ記録に、申請中の修正は1つだけ
CREATE UNIQUE INDEX requests_one_pending_per_target ON requests (target_session_id)
    WHERE status = 'PENDING' AND target_session_id IS NOT NULL;
CREATE INDEX requests_employee ON requests (employee_id, created_at DESC);
CREATE INDEX requests_status ON requests (status);

-- 承認ルートの各段。申請を出した時点のルートを写して持つ（あとで設定が変わっても、進行中の申請は変わらない）。
CREATE TABLE request_steps (
    id                   BIGSERIAL    PRIMARY KEY,
    request_id           BIGINT       NOT NULL REFERENCES requests (id) ON DELETE CASCADE,
    step_no              INT          NOT NULL CHECK (step_no >= 1),
    -- 承認者の決め方：MANAGER（直属の上長）/ MANAGER_OF_MANAGER（上長の上長）/ EMPLOYEE（指定した社員）/ ADMIN（管理者）
    resolver             VARCHAR(30)  NOT NULL CHECK (resolver IN ('MANAGER', 'MANAGER_OF_MANAGER', 'EMPLOYEE', 'ADMIN')),
    resolver_employee_id BIGINT       REFERENCES employees (id),
    -- 待機中 / 承認待ち / 承認 / 差戻し / 省略
    status               VARCHAR(20)  NOT NULL CHECK (status IN ('WAITING', 'PENDING', 'APPROVED', 'REJECTED', 'SKIPPED')),
    -- 申請者（自己承認を DB でも防ぐための写し）
    applicant_id         BIGINT       NOT NULL REFERENCES employees (id),
    decided_by           BIGINT       REFERENCES employees (id),
    decided_at           TIMESTAMPTZ,
    decision_comment     VARCHAR(200),
    CONSTRAINT request_steps_unique_no UNIQUE (request_id, step_no),
    CONSTRAINT request_steps_employee_resolver CHECK (resolver <> 'EMPLOYEE' OR resolver_employee_id IS NOT NULL),
    CONSTRAINT request_steps_no_self_approval CHECK (decided_by IS NULL OR decided_by <> applicant_id),
    CONSTRAINT request_steps_decided CHECK ((status IN ('APPROVED', 'REJECTED')) = (decided_by IS NOT NULL AND decided_at IS NOT NULL))
);

-- 履歴（誰が・いつ・何をしたか）
CREATE TABLE request_events (
    id            BIGSERIAL    PRIMARY KEY,
    request_id    BIGINT       NOT NULL REFERENCES requests (id) ON DELETE CASCADE,
    step_no       INT,
    action        VARCHAR(20)  NOT NULL CHECK (action IN ('SUBMITTED', 'APPROVED', 'REJECTED', 'WITHDRAWN', 'SKIPPED')),
    -- 操作した社員（段の省略はシステムが行うので NULL）
    actor_id      BIGINT       REFERENCES employees (id),
    at            TIMESTAMPTZ  NOT NULL,
    event_comment VARCHAR(200)
);
CREATE INDEX request_events_request ON request_events (request_id, id);
