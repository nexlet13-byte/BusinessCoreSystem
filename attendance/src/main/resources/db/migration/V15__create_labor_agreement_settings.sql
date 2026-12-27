-- J4a：月次の集計の設定（会社に1つ）：36協定と、日付の境界。V1〜V14 は適用済みの環境があるので書き換えず、ここで足す。
-- 特別条項の有無と、36協定の「年」の起算月で、月次の集計の警告（月45時間・年360時間など）の判定が変わる。
CREATE TABLE labor_agreement_settings (
    -- 1行だけ持つ（id は常に 1）
    id                 SMALLINT    PRIMARY KEY CHECK (id = 1),
    -- 特別条項（臨時的な特別の事情による上限の引き上げ）が結ばれているか
    has_special_clause BOOLEAN     NOT NULL DEFAULT FALSE,
    -- 36協定の対象期間（1年）の最初の月（1〜12）
    year_start_month   SMALLINT    NOT NULL DEFAULT 1 CHECK (year_start_month BETWEEN 1 AND 12),
    -- 日付の境界（勤務日を決める時刻。出勤の時刻からこれを引いた日付が勤務日）。0:00〜12:00、分単位
    day_boundary       TIME        NOT NULL DEFAULT '05:00'
        CHECK (day_boundary BETWEEN TIME '00:00' AND TIME '12:00' AND EXTRACT(SECOND FROM day_boundary) = 0),
    updated_at         TIMESTAMPTZ NOT NULL,
    -- 最後に変更した管理者（初期の行は NULL）
    updated_by_id      BIGINT REFERENCES employees (id),
    version            BIGINT      NOT NULL DEFAULT 0
);

-- 初期値：特別条項なし、年の起算は1月、日付の境界は5:00
INSERT INTO labor_agreement_settings (id, has_special_clause, year_start_month, updated_at, version)
VALUES (1, FALSE, 1, now(), 0);
