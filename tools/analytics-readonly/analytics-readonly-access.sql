-- =====================================================
-- DRAFT — read-only analytics access to the recorder data
-- NOT a migration. Lives in tools/ so ManagedMigrationRunner never runs it
-- (it only runs SQL embedded from migrations/managed).
--
-- Why: Michael asked (Slack, 2026-10-16) for wider database access than the
-- agent API's five fixed queries, "might make analysis much easier".
-- On 2026-10-14 the agent API was chosen instead of a database role
-- (toptutor-main 40-processes/log.md). Khanh, 2026-10-21: keep the agent API
-- and MCP, add this SQL access next to it, including the report-text view.
-- Run it only after the database has a backup and the DPIA names it.
--
-- What it gives: one schema `analytics` with views over `recorder.*` and the
-- tutors in `public.users`. No names, phone numbers, Zalo IDs, IP addresses
-- or storage keys; free text only in analytics.lesson_reports. Transcripts are files in
-- Storage, not rows, so they stay agent-API only.
--
-- How to run (Supabase SQL editor or psql as postgres), in order:
--   1. Part A: schema and views (safe to re-run).
--   2. Part B: the group role and grants (safe to re-run).
--   3. Part C: one LOGIN role per person. The password is set in psql with
--      \password, never written in this file or in git.
--   4. Part D: the checks must return what the comments say.
-- Undo: Part E.
-- =====================================================


-- =====================================================
-- PART A: schema and views
-- Views run with their owner's rights (postgres), so the reader needs no
-- grant on recorder.* or public.*. Only the columns listed are reachable.
-- =====================================================
CREATE SCHEMA IF NOT EXISTS analytics;
REVOKE ALL ON SCHEMA analytics FROM PUBLIC;

-- Tutors: opaque ID only.
CREATE OR REPLACE VIEW analytics.tutors AS
SELECT u.user_id   AS tutor_id,
       u.created_at,
       u.status,
       u.is_deleted
FROM public.users u
WHERE u.user_id IN (SELECT DISTINCT tutor_id FROM recorder.students
                    UNION SELECT DISTINCT tutor_id FROM recorder.lessons);

-- Pupils: grade, subject, consent and timetable dates; no name, no parent.
CREATE OR REPLACE VIEW analytics.students AS
SELECT s.student_id,
       s.tutor_id,
       s.grade,
       s.subject,
       s.consent_status,
       s.consent_version,
       s.consent_at,
       (s.parent_id IS NOT NULL) AS parent_linked,
       s.schedule_from,
       s.schedule_until,
       s.created_at,
       s.archived_at
FROM recorder.students s;

-- Lessons: timing, sizes and every status; no storage keys, no report text.
CREATE OR REPLACE VIEW analytics.lessons AS
SELECT l.lesson_id,
       l.student_id,
       l.tutor_id,
       l.class_session_id,
       l.subject,
       l.status,
       l.ai_status,
       l.transcript_status,
       l.delivery_channel,
       l.delivery_status,
       l.scheduled_start,
       l.scheduled_end,
       l.started_at,
       l.ended_at,
       l.duration_sec,
       l.part_count,
       l.bytes,
       l.approved_at,
       l.sent_at,
       l.audio_deleted_at,
       l.created_at,
       l.updated_at
FROM recorder.lessons l;

-- Tutor flags on the AI draft: reason only, the tutor's note left out.
CREATE OR REPLACE VIEW analytics.ai_feedback AS
SELECT f.feedback_id,
       f.lesson_id,
       f.tutor_id,
       f.reason,
       f.created_at
FROM recorder.ai_feedback f;

-- Consent history: what happened and how; no IP, user agent, Zalo UID or parent.
CREATE OR REPLACE VIEW analytics.consent_events AS
SELECT e.event_id,
       e.student_id,
       e.action,
       e.method,
       e.consent_version,
       e.created_at
FROM recorder.consent_events e;

-- Report text and the AI draft, granted in Part B (Khanh, 2026-10-21). Free
-- text that tutors and the model write can contain a pupil's first name; the
-- agent API already returns the same fields.
CREATE OR REPLACE VIEW analytics.lesson_reports AS
SELECT l.lesson_id,
       l.ai_result,
       l.report_content,
       l.report_homework,
       l.report_notes,
       l.zalo_content,
       l.zalo_homework,
       l.zalo_notes
FROM recorder.lessons l;


-- =====================================================
-- PART B: group role with read access to the default views only
-- =====================================================
DO $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'analytics_reader') THEN
    CREATE ROLE analytics_reader NOLOGIN;
  END IF;
END $$;

GRANT USAGE ON SCHEMA analytics TO analytics_reader;
GRANT SELECT ON analytics.tutors, analytics.students, analytics.lessons,
                analytics.ai_feedback, analytics.consent_events,
                analytics.lesson_reports
      TO analytics_reader;


-- =====================================================
-- PART C: one login per person (example: Michael). Run in psql, then:
--   \password analytics_michael
-- Hand the password over through the password manager, as with agent keys.
-- =====================================================
DO $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'analytics_michael') THEN
    CREATE ROLE analytics_michael LOGIN INHERIT CONNECTION LIMIT 2;
  END IF;
END $$;
GRANT analytics_reader TO analytics_michael;
ALTER ROLE analytics_michael SET statement_timeout = '30s';
ALTER ROLE analytics_michael SET idle_in_transaction_session_timeout = '60s';
ALTER ROLE analytics_michael SET default_transaction_read_only = on;
ALTER ROLE analytics_michael SET search_path = analytics;
-- Read logging per person. Needs the pgaudit extension enabled in Supabase
-- (Database → Extensions); skip this line if it is not:
-- ALTER ROLE analytics_michael SET pgaudit.log = 'read';


-- =====================================================
-- PART D: checks — run as analytics_michael (SET ROLE analytics_michael;)
-- =====================================================
-- Must work:
--   SELECT count(*) FROM analytics.lessons;
--   SELECT count(*) FROM analytics.lesson_reports;
-- Must fail with "permission denied":
--   SELECT 1 FROM recorder.students LIMIT 1;
--   SELECT 1 FROM public.users LIMIT 1;
--   INSERT INTO analytics.lessons (lesson_id) VALUES (gen_random_uuid());
-- As postgres, the role must hold no table grant outside analytics:
--   SELECT table_schema, table_name, privilege_type
--   FROM information_schema.role_table_grants
--   WHERE grantee IN ('analytics_reader', 'analytics_michael')
--     AND table_schema <> 'analytics';     -- expect 0 rows
-- Connect through the Supabase pooler with SSL (sslmode=require).


-- =====================================================
-- PART E: undo
-- =====================================================
-- REVOKE analytics_reader FROM analytics_michael;
-- DROP ROLE IF EXISTS analytics_michael;
-- REVOKE ALL ON ALL TABLES IN SCHEMA analytics FROM analytics_reader;
-- REVOKE USAGE ON SCHEMA analytics FROM analytics_reader;
-- DROP ROLE IF EXISTS analytics_reader;
-- DROP SCHEMA IF EXISTS analytics CASCADE;
