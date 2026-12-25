-- J3c-2：時間外・休日労働の申請と、その取消。V12 までは適用済みの環境があるので書き換えず、ここで足す。

-- 1) 申請の種類に、時間外・休日労働（OVERTIME）とその取消（OVERTIME_CANCEL）を足す。
ALTER TABLE requests DROP CONSTRAINT requests_type_check;
ALTER TABLE requests ADD CONSTRAINT requests_type_check
    CHECK (type IN ('PUNCH_CORRECTION', 'LEAVE', 'LEAVE_CANCEL', 'OVERTIME', 'OVERTIME_CANCEL'));

-- 2) 承認ルートの設定も、時間外・休日労働の種類で持てるようにする（取消は、元の申請のルートを使う）。
ALTER TABLE department_routes DROP CONSTRAINT department_routes_request_type_check;
ALTER TABLE department_routes ADD CONSTRAINT department_routes_request_type_check
    CHECK (request_type IN ('PUNCH_CORRECTION', 'LEAVE', 'OVERTIME'));
ALTER TABLE employee_routes DROP CONSTRAINT employee_routes_request_type_check;
ALTER TABLE employee_routes ADD CONSTRAINT employee_routes_request_type_check
    CHECK (request_type IN ('PUNCH_CORRECTION', 'LEAVE', 'OVERTIME'));

-- 3) 時間外・休日労働の中身。休暇と同じく、申請の表に列を足す。
ALTER TABLE requests
    -- 種類：時間外 / 休日労働
    ADD COLUMN overtime_kind    VARCHAR(10) CHECK (overtime_kind IN ('OVERTIME', 'HOLIDAY')),
    -- 勤務日（日本時間の日付。開始の日）
    ADD COLUMN overtime_date    DATE,
    -- 開始・終了の時刻（終了は翌日になりうる）
    ADD COLUMN overtime_start   TIMESTAMPTZ,
    ADD COLUMN overtime_end     TIMESTAMPTZ,
    -- 時間（分。提出時に数えて保存）
    ADD COLUMN overtime_minutes INT,
    -- 事前 / 事後（提出した時点で、開始がまだ先なら事前、すでに過ぎていれば事後）
    ADD COLUMN overtime_timing  VARCHAR(10) CHECK (overtime_timing IN ('PRIOR', 'AFTER'));

-- 重なり判定のための時間の範囲（始まりを含み、終わりを含まない）。終わりが始まり以前の行は範囲を作らない（CHECK が拒否する）。
ALTER TABLE requests ADD COLUMN overtime_period TSTZRANGE GENERATED ALWAYS AS (
    CASE
        WHEN overtime_start IS NOT NULL AND overtime_end IS NOT NULL AND overtime_end > overtime_start
            THEN tstzrange(overtime_start, overtime_end, '[)')
        ELSE NULL
    END) STORED;

-- 時間外・休日労働は、列がそろっていて、終わりが始まりより後、1分以上12時間以内で、分が時刻の差と一致する。
ALTER TABLE requests ADD CONSTRAINT requests_overtime_fields CHECK (
    type <> 'OVERTIME'
    OR (overtime_kind IS NOT NULL AND overtime_date IS NOT NULL AND overtime_start IS NOT NULL
        AND overtime_end IS NOT NULL AND overtime_minutes IS NOT NULL AND overtime_timing IS NOT NULL
        AND overtime_end > overtime_start AND overtime_minutes BETWEEN 1 AND 720
        AND overtime_minutes * 60 = EXTRACT(EPOCH FROM (overtime_end - overtime_start))));
-- 時間外・休日労働でない申請は、その列を持たない。
ALTER TABLE requests ADD CONSTRAINT requests_overtime_fields_only_overtime CHECK (
    type = 'OVERTIME'
    OR (overtime_kind IS NULL AND overtime_date IS NULL AND overtime_start IS NULL AND overtime_end IS NULL
        AND overtime_minutes IS NULL AND overtime_timing IS NULL));

-- 4) 取消のしくみを、休暇と時間外・休日労働の両方に使えるようにする（制約・索引の名前は同じ）。
--    取消の指す先が同じ種類の申請であること（LEAVE_CANCEL→LEAVE、OVERTIME_CANCEL→OVERTIME）は、アプリで守る。
ALTER TABLE requests DROP CONSTRAINT requests_cancel_target;
ALTER TABLE requests ADD CONSTRAINT requests_cancel_target CHECK (
    (type IN ('LEAVE_CANCEL', 'OVERTIME_CANCEL')) = (target_request_id IS NOT NULL)
    AND target_request_id IS DISTINCT FROM id);
ALTER TABLE requests DROP CONSTRAINT requests_cancelled_by;
ALTER TABLE requests ADD CONSTRAINT requests_cancelled_by CHECK (
    cancelled_by_id IS NULL OR (type IN ('LEAVE', 'OVERTIME') AND status = 'APPROVED' AND cancelled_by_id <> id));
DROP INDEX requests_one_pending_cancel;
CREATE UNIQUE INDEX requests_one_pending_cancel ON requests (target_request_id)
    WHERE type IN ('LEAVE_CANCEL', 'OVERTIME_CANCEL') AND status = 'PENDING';
DROP INDEX requests_one_approved_cancel;
CREATE UNIQUE INDEX requests_one_approved_cancel ON requests (target_request_id)
    WHERE type IN ('LEAVE_CANCEL', 'OVERTIME_CANCEL') AND status = 'APPROVED';

-- 5) 同じ社員の、申請中か承認済み（取り消されていない）の時間外・休日労働は、時間が重ならない。
ALTER TABLE requests ADD CONSTRAINT requests_overtime_no_overlap
    EXCLUDE USING gist (employee_id WITH =, overtime_period WITH &&)
    WHERE (type = 'OVERTIME' AND status IN ('PENDING', 'APPROVED') AND cancelled_by_id IS NULL);

-- 6) 社員ごとの日付の検索に合う索引。
CREATE INDEX requests_overtime_employee ON requests (employee_id, overtime_date) WHERE type = 'OVERTIME';
