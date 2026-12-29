-- 勤怠管理システム（PostgreSQL）の参照切れの確認。
-- このシステムは DB に外部キー制約を作らないので、データを手で直した後はこの SQL を実行する。
-- 1行も返らなければ、参照切れはない。返った行は、table_name の行の column_name が、referenced_table に存在しない値（missing_value）を指している。
-- 関係を追加・削除したときは、この SQL も直す（結合テスト AttendanceReferencesTest が、V18 までの外部キーと突き合わせる）。

SELECT 'employees' AS table_name, 'department_id' AS column_name, 'departments' AS referenced_table, x.department_id AS missing_value
FROM employees AS x
WHERE x.department_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM departments AS r WHERE r.id = x.department_id)
UNION ALL
SELECT 'employees' AS table_name, 'manager_id' AS column_name, 'employees' AS referenced_table, x.manager_id AS missing_value
FROM employees AS x
WHERE x.manager_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.manager_id)
UNION ALL
SELECT 'employees' AS table_name, 'work_pattern_id' AS column_name, 'work_patterns' AS referenced_table, x.work_pattern_id AS missing_value
FROM employees AS x
WHERE x.work_pattern_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM work_patterns AS r WHERE r.id = x.work_pattern_id)
UNION ALL
SELECT 'work_sessions' AS table_name, 'employee_id' AS column_name, 'employees' AS referenced_table, x.employee_id AS missing_value
FROM work_sessions AS x
WHERE x.employee_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.employee_id)
UNION ALL
SELECT 'requests' AS table_name, 'cancelled_by_id' AS column_name, 'requests' AS referenced_table, x.cancelled_by_id AS missing_value
FROM requests AS x
WHERE x.cancelled_by_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM requests AS r WHERE r.id = x.cancelled_by_id)
UNION ALL
SELECT 'requests' AS table_name, 'compensates_request_id' AS column_name, 'requests' AS referenced_table, x.compensates_request_id AS missing_value
FROM requests AS x
WHERE x.compensates_request_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM requests AS r WHERE r.id = x.compensates_request_id)
UNION ALL
SELECT 'requests' AS table_name, 'employee_id' AS column_name, 'employees' AS referenced_table, x.employee_id AS missing_value
FROM requests AS x
WHERE x.employee_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.employee_id)
UNION ALL
SELECT 'requests' AS table_name, 'target_request_id' AS column_name, 'requests' AS referenced_table, x.target_request_id AS missing_value
FROM requests AS x
WHERE x.target_request_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM requests AS r WHERE r.id = x.target_request_id)
UNION ALL
SELECT 'requests' AS table_name, 'target_session_id' AS column_name, 'work_sessions' AS referenced_table, x.target_session_id AS missing_value
FROM requests AS x
WHERE x.target_session_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM work_sessions AS r WHERE r.id = x.target_session_id)
UNION ALL
SELECT 'request_steps' AS table_name, 'acted_for_id' AS column_name, 'employees' AS referenced_table, x.acted_for_id AS missing_value
FROM request_steps AS x
WHERE x.acted_for_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.acted_for_id)
UNION ALL
SELECT 'request_steps' AS table_name, 'applicant_id' AS column_name, 'employees' AS referenced_table, x.applicant_id AS missing_value
FROM request_steps AS x
WHERE x.applicant_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.applicant_id)
UNION ALL
SELECT 'request_steps' AS table_name, 'decided_by' AS column_name, 'employees' AS referenced_table, x.decided_by AS missing_value
FROM request_steps AS x
WHERE x.decided_by IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.decided_by)
UNION ALL
SELECT 'request_steps' AS table_name, 'request_id' AS column_name, 'requests' AS referenced_table, x.request_id AS missing_value
FROM request_steps AS x
WHERE x.request_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM requests AS r WHERE r.id = x.request_id)
UNION ALL
SELECT 'request_steps' AS table_name, 'resolver_employee_id' AS column_name, 'employees' AS referenced_table, x.resolver_employee_id AS missing_value
FROM request_steps AS x
WHERE x.resolver_employee_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.resolver_employee_id)
UNION ALL
SELECT 'request_events' AS table_name, 'acted_for_id' AS column_name, 'employees' AS referenced_table, x.acted_for_id AS missing_value
FROM request_events AS x
WHERE x.acted_for_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.acted_for_id)
UNION ALL
SELECT 'request_events' AS table_name, 'actor_id' AS column_name, 'employees' AS referenced_table, x.actor_id AS missing_value
FROM request_events AS x
WHERE x.actor_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.actor_id)
UNION ALL
SELECT 'request_events' AS table_name, 'request_id' AS column_name, 'requests' AS referenced_table, x.request_id AS missing_value
FROM request_events AS x
WHERE x.request_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM requests AS r WHERE r.id = x.request_id)
UNION ALL
SELECT 'work_session_revisions' AS table_name, 'request_id' AS column_name, 'requests' AS referenced_table, x.request_id AS missing_value
FROM work_session_revisions AS x
WHERE x.request_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM requests AS r WHERE r.id = x.request_id)
UNION ALL
SELECT 'work_session_revisions' AS table_name, 'revised_by_id' AS column_name, 'employees' AS referenced_table, x.revised_by_id AS missing_value
FROM work_session_revisions AS x
WHERE x.revised_by_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.revised_by_id)
UNION ALL
SELECT 'work_session_revisions' AS table_name, 'session_id' AS column_name, 'work_sessions' AS referenced_table, x.session_id AS missing_value
FROM work_session_revisions AS x
WHERE x.session_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM work_sessions AS r WHERE r.id = x.session_id)
UNION ALL
SELECT 'department_routes' AS table_name, 'department_id' AS column_name, 'departments' AS referenced_table, x.department_id AS missing_value
FROM department_routes AS x
WHERE x.department_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM departments AS r WHERE r.id = x.department_id)
UNION ALL
SELECT 'department_routes' AS table_name, 'resolver_employee_id' AS column_name, 'employees' AS referenced_table, x.resolver_employee_id AS missing_value
FROM department_routes AS x
WHERE x.resolver_employee_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.resolver_employee_id)
UNION ALL
SELECT 'employee_routes' AS table_name, 'employee_id' AS column_name, 'employees' AS referenced_table, x.employee_id AS missing_value
FROM employee_routes AS x
WHERE x.employee_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.employee_id)
UNION ALL
SELECT 'employee_routes' AS table_name, 'resolver_employee_id' AS column_name, 'employees' AS referenced_table, x.resolver_employee_id AS missing_value
FROM employee_routes AS x
WHERE x.resolver_employee_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.resolver_employee_id)
UNION ALL
SELECT 'approval_delegations' AS table_name, 'created_by' AS column_name, 'employees' AS referenced_table, x.created_by AS missing_value
FROM approval_delegations AS x
WHERE x.created_by IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.created_by)
UNION ALL
SELECT 'approval_delegations' AS table_name, 'delegate_id' AS column_name, 'employees' AS referenced_table, x.delegate_id AS missing_value
FROM approval_delegations AS x
WHERE x.delegate_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.delegate_id)
UNION ALL
SELECT 'approval_delegations' AS table_name, 'delegator_id' AS column_name, 'employees' AS referenced_table, x.delegator_id AS missing_value
FROM approval_delegations AS x
WHERE x.delegator_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.delegator_id)
UNION ALL
SELECT 'paid_leave_grants' AS table_name, 'created_by_id' AS column_name, 'employees' AS referenced_table, x.created_by_id AS missing_value
FROM paid_leave_grants AS x
WHERE x.created_by_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.created_by_id)
UNION ALL
SELECT 'paid_leave_grants' AS table_name, 'employee_id' AS column_name, 'employees' AS referenced_table, x.employee_id AS missing_value
FROM paid_leave_grants AS x
WHERE x.employee_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.employee_id)
UNION ALL
SELECT 'paid_leave_grants' AS table_name, 'revoked_by_id' AS column_name, 'employees' AS referenced_table, x.revoked_by_id AS missing_value
FROM paid_leave_grants AS x
WHERE x.revoked_by_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.revoked_by_id)
UNION ALL
SELECT 'labor_agreement_settings' AS table_name, 'updated_by_id' AS column_name, 'employees' AS referenced_table, x.updated_by_id AS missing_value
FROM labor_agreement_settings AS x
WHERE x.updated_by_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.updated_by_id)
UNION ALL
SELECT 'month_closings' AS table_name, 'closed_by_id' AS column_name, 'employees' AS referenced_table, x.closed_by_id AS missing_value
FROM month_closings AS x
WHERE x.closed_by_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.closed_by_id)
UNION ALL
SELECT 'month_closings' AS table_name, 'reopened_by_id' AS column_name, 'employees' AS referenced_table, x.reopened_by_id AS missing_value
FROM month_closings AS x
WHERE x.reopened_by_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.reopened_by_id)
UNION ALL
SELECT 'month_closing_totals' AS table_name, 'closing_id' AS column_name, 'month_closings' AS referenced_table, x.closing_id AS missing_value
FROM month_closing_totals AS x
WHERE x.closing_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM month_closings AS r WHERE r.id = x.closing_id)
UNION ALL
SELECT 'month_closing_totals' AS table_name, 'employee_id' AS column_name, 'employees' AS referenced_table, x.employee_id AS missing_value
FROM month_closing_totals AS x
WHERE x.employee_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.employee_id)
UNION ALL
SELECT 'payroll_settings' AS table_name, 'updated_by_id' AS column_name, 'employees' AS referenced_table, x.updated_by_id AS missing_value
FROM payroll_settings AS x
WHERE x.updated_by_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.updated_by_id)
UNION ALL
SELECT 'employee_payroll_profiles' AS table_name, 'employee_id' AS column_name, 'employees' AS referenced_table, x.employee_id AS missing_value
FROM employee_payroll_profiles AS x
WHERE x.employee_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.employee_id)
UNION ALL
SELECT 'employee_payroll_profiles' AS table_name, 'updated_by_id' AS column_name, 'employees' AS referenced_table, x.updated_by_id AS missing_value
FROM employee_payroll_profiles AS x
WHERE x.updated_by_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.updated_by_id)
UNION ALL
SELECT 'payroll_runs' AS table_name, 'calculated_by_id' AS column_name, 'employees' AS referenced_table, x.calculated_by_id AS missing_value
FROM payroll_runs AS x
WHERE x.calculated_by_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.calculated_by_id)
UNION ALL
SELECT 'payroll_runs' AS table_name, 'closing_id' AS column_name, 'month_closings' AS referenced_table, x.closing_id AS missing_value
FROM payroll_runs AS x
WHERE x.closing_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM month_closings AS r WHERE r.id = x.closing_id)
UNION ALL
SELECT 'payroll_runs' AS table_name, 'confirmed_by_id' AS column_name, 'employees' AS referenced_table, x.confirmed_by_id AS missing_value
FROM payroll_runs AS x
WHERE x.confirmed_by_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.confirmed_by_id)
UNION ALL
SELECT 'payroll_slips' AS table_name, 'employee_id' AS column_name, 'employees' AS referenced_table, x.employee_id AS missing_value
FROM payroll_slips AS x
WHERE x.employee_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM employees AS r WHERE r.id = x.employee_id)
UNION ALL
SELECT 'payroll_slips' AS table_name, 'run_id' AS column_name, 'payroll_runs' AS referenced_table, x.run_id AS missing_value
FROM payroll_slips AS x
WHERE x.run_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM payroll_runs AS r WHERE r.id = x.run_id)
ORDER BY table_name, column_name;
