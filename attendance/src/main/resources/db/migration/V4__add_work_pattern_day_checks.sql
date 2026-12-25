-- 勤務区分の曜日の列に、値の検査を足す（不正な値が1件入ると、勤務区分の一覧が開けなくなるのを防ぐ）。
-- 法定休日の曜日は、曜日名の7つのどれか。
ALTER TABLE work_patterns ADD CONSTRAINT work_patterns_legal_holiday_day_check
    CHECK (legal_holiday_day IN ('MONDAY', 'TUESDAY', 'WEDNESDAY', 'THURSDAY', 'FRIDAY', 'SATURDAY', 'SUNDAY'));
-- 所定休日の曜日は、曜日名をカンマでつないだもの（空もよい）。
ALTER TABLE work_patterns ADD CONSTRAINT work_patterns_scheduled_off_days_check
    CHECK (scheduled_off_days ~ '^((MONDAY|TUESDAY|WEDNESDAY|THURSDAY|FRIDAY|SATURDAY|SUNDAY)(,(MONDAY|TUESDAY|WEDNESDAY|THURSDAY|FRIDAY|SATURDAY|SUNDAY))*)?$');
