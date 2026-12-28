-- J4b-3：代休と休日労働の対応づけ。V16 までは適用済みの環境があるので書き換えず、ここで足す。

-- 1) 代休（休暇の種類が COMPENSATORY）の申請が、どの休日労働の代わりかを指す。
--    「代休なら必ず指す」は、V17 より前の代休（指す先がない）を壊さないため DB では強制せず、アプリで守る。
--    持てるのは代休だけで、自分自身は指せない。指す先が「本人の、休日労働の申請」であることと、
--    1件の休日労働に有効な代休が合計1日までであることは、アプリで守る（休日労働の行をロックして検査する）。
ALTER TABLE requests
    ADD COLUMN compensates_request_id BIGINT REFERENCES requests (id);
ALTER TABLE requests ADD CONSTRAINT requests_compensates_only_compensatory CHECK (
    compensates_request_id IS NULL
    OR (type = 'LEAVE' AND leave_kind = 'COMPENSATORY' AND compensates_request_id <> id));

-- 休日労働ごとの、ひもづいた代休の検索に合う索引。
CREATE INDEX requests_compensates ON requests (compensates_request_id) WHERE compensates_request_id IS NOT NULL;

-- 2) 代休を取れる期限（休日労働の日から何か月以内か）。0 は期限なし。初期値の3か月は、確認せずに置いた値。
ALTER TABLE labor_agreement_settings
    ADD COLUMN compensatory_deadline_months SMALLINT NOT NULL DEFAULT 3
        CHECK (compensatory_deadline_months BETWEEN 0 AND 12);
