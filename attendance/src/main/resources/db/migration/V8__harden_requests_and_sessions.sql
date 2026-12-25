-- J3a のレビューによる強化。V6・V7 は適用済みの環境があるので書き換えず、ここで足す。

-- 1) 勤務の記録は、同じ社員の時間帯が重ならない（同時の承認・打刻でも、DB が2つ目を拒否する）。
--    勤務中の記録（退勤なし）は、出勤から先がずっと続く範囲として扱う。範囲は「始まりを含み、終わりを含まない」ので、
--    退勤と次の出勤が同じ時刻でも重ならない。
CREATE EXTENSION IF NOT EXISTS btree_gist;
ALTER TABLE work_sessions
    ADD CONSTRAINT work_sessions_no_overlap
    EXCLUDE USING gist (employee_id WITH =, tstzrange(clock_in, clock_out) WITH &&);

-- 2) 同じ人が、同じ申請の2つの段を承認することはできない（アプリの規則を DB でも守る）。
CREATE UNIQUE INDEX request_steps_one_approval_per_person ON request_steps (request_id, decided_by)
    WHERE status = 'APPROVED';

-- 3) 承認・差戻しの記録の整合：決裁した段は承認者と時刻の両方を持ち、していない段はどちらも持たない。
ALTER TABLE request_steps DROP CONSTRAINT request_steps_decided;
ALTER TABLE request_steps ADD CONSTRAINT request_steps_decided CHECK (
    (status IN ('APPROVED', 'REJECTED') AND decided_by IS NOT NULL AND decided_at IS NOT NULL)
    OR (status NOT IN ('APPROVED', 'REJECTED') AND decided_by IS NULL AND decided_at IS NULL));

-- 4) 承認待ちの一覧に合う索引（承認済みが増えても、申請中だけを引ける）。
DROP INDEX requests_status;
CREATE INDEX requests_pending ON requests (created_at, id) WHERE status = 'PENDING';
