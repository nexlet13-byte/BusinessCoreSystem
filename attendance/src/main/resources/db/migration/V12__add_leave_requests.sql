-- J3c-1：休暇の申請と、確定した休暇の取消。V6・V10 は適用済みの環境があるので書き換えず、ここで足す。

-- 1) 申請の種類に、休暇（LEAVE）と休暇の取消（LEAVE_CANCEL）を足す。
ALTER TABLE requests DROP CONSTRAINT requests_type_check;
ALTER TABLE requests ADD CONSTRAINT requests_type_check
    CHECK (type IN ('PUNCH_CORRECTION', 'LEAVE', 'LEAVE_CANCEL'));

-- 2) 承認ルートの設定も、休暇の種類で持てるようにする（休暇の取消は、休暇のルートを使う）。
ALTER TABLE department_routes DROP CONSTRAINT department_routes_request_type_check;
ALTER TABLE department_routes ADD CONSTRAINT department_routes_request_type_check
    CHECK (request_type IN ('PUNCH_CORRECTION', 'LEAVE'));
ALTER TABLE employee_routes DROP CONSTRAINT employee_routes_request_type_check;
ALTER TABLE employee_routes ADD CONSTRAINT employee_routes_request_type_check
    CHECK (request_type IN ('PUNCH_CORRECTION', 'LEAVE'));

-- 3) 休暇の中身。打刻の修正と同じく、申請の表に列を足す（種類ごとの必須・禁止は CHECK で守る）。
ALTER TABLE requests
    -- 休暇の種類：年次有給休暇 / 欠勤 / 代休 / 特別休暇
    ADD COLUMN leave_kind  VARCHAR(20) CHECK (leave_kind IN ('PAID', 'ABSENCE', 'COMPENSATORY', 'SPECIAL')),
    -- 単位：全日 / 午前休 / 午後休
    ADD COLUMN leave_unit  VARCHAR(10) CHECK (leave_unit IN ('FULL', 'AM', 'PM')),
    -- 期間（日本時間の日付。両端を含む。半日は同じ日）
    ADD COLUMN leave_start DATE,
    ADD COLUMN leave_end   DATE,
    -- 所定の勤務日の日数（提出時に数えて保存。全日は整数、半日は 0.5）
    ADD COLUMN leave_days  NUMERIC(4, 1),
    -- 取消の申請が、取り消す元の休暇を指す
    ADD COLUMN target_request_id BIGINT REFERENCES requests (id),
    -- 取消が確定したとき、元の休暇に、確定した取消の申請の主キーを入れる
    ADD COLUMN cancelled_by_id   BIGINT REFERENCES requests (id);

-- 休暇の期間を、重なり判定のための範囲にする（全日 = その日の 0:00 〜 終了日の翌 0:00、午前 = 0:00〜12:00、午後 = 12:00〜翌 0:00）。
-- 午前休と午後休は同じ日に取れる。範囲は「始まりを含み、終わりを含まない」。
ALTER TABLE requests ADD COLUMN leave_period TSRANGE GENERATED ALWAYS AS (
    CASE
        WHEN leave_start IS NULL OR leave_end IS NULL OR leave_unit IS NULL THEN NULL
        WHEN leave_unit = 'FULL' THEN tsrange(leave_start::timestamp, (leave_end + 1)::timestamp, '[)')
        WHEN leave_unit = 'AM' THEN tsrange(leave_start::timestamp, leave_start::timestamp + INTERVAL '12 hours', '[)')
        ELSE tsrange(leave_start::timestamp + INTERVAL '12 hours', (leave_start + 1)::timestamp, '[)')
    END) STORED;

-- 休暇は、種類・単位・期間・日数がそろっていて、半日は1日だけ、日数は期間の日数以内。
ALTER TABLE requests ADD CONSTRAINT requests_leave_fields CHECK (
    type <> 'LEAVE'
    OR (leave_kind IS NOT NULL AND leave_unit IS NOT NULL AND leave_start IS NOT NULL AND leave_end IS NOT NULL
        AND leave_days IS NOT NULL AND leave_start <= leave_end AND leave_days > 0
        AND leave_days <= (leave_end - leave_start + 1)
        AND ((leave_unit = 'FULL' AND leave_days = trunc(leave_days))
             OR (leave_unit <> 'FULL' AND leave_start = leave_end AND leave_days = 0.5))));
-- 休暇でない申請は、休暇の列を持たない。
ALTER TABLE requests ADD CONSTRAINT requests_leave_fields_only_leave CHECK (
    type = 'LEAVE'
    OR (leave_kind IS NULL AND leave_unit IS NULL AND leave_start IS NULL AND leave_end IS NULL
        AND leave_days IS NULL));
-- 取消の申請は、取り消す元の休暇を必ず指し、それ以外の申請は指さない。
ALTER TABLE requests ADD CONSTRAINT requests_cancel_target CHECK (
    (type = 'LEAVE_CANCEL') = (target_request_id IS NOT NULL) AND target_request_id IS DISTINCT FROM id);
-- 取り消されるのは、承認済みの休暇だけ。
ALTER TABLE requests ADD CONSTRAINT requests_cancelled_by CHECK (
    cancelled_by_id IS NULL OR (type = 'LEAVE' AND status = 'APPROVED' AND cancelled_by_id <> id));

-- 4) 同じ社員の、申請中か承認済み（取り消されていない）の休暇は、期間が重ならない。同時の提出でも DB が2つ目を拒否する。
ALTER TABLE requests ADD CONSTRAINT requests_leave_no_overlap
    EXCLUDE USING gist (employee_id WITH =, leave_period WITH &&)
    WHERE (type = 'LEAVE' AND status IN ('PENDING', 'APPROVED') AND cancelled_by_id IS NULL);

-- 5) 同じ休暇に、申請中の取消は1つだけ。確定した取消も1つだけ。1つの取消は1つの休暇だけを取り消す。
CREATE UNIQUE INDEX requests_one_pending_cancel ON requests (target_request_id)
    WHERE type = 'LEAVE_CANCEL' AND status = 'PENDING';
CREATE UNIQUE INDEX requests_one_approved_cancel ON requests (target_request_id)
    WHERE type = 'LEAVE_CANCEL' AND status = 'APPROVED';
CREATE UNIQUE INDEX requests_one_cancelled_by ON requests (cancelled_by_id) WHERE cancelled_by_id IS NOT NULL;

-- 6) 社員ごとの休暇の一覧・期間の検索に合う索引。
CREATE INDEX requests_leave_employee ON requests (employee_id, leave_start) WHERE type = 'LEAVE';
