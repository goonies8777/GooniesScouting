-- ============================================================================
-- Goonies Scout (FTC Team #8777) — Supabase PostgreSQL Schema Setup
-- Run this script once in your Supabase SQL Editor.
-- ============================================================================

create table if not exists public.match_records (
    record_id       uuid primary key,
    event_key       text not null,
    match_key       text not null,
    team_number     int4 not null,
    alliance        text not null check (alliance in ('Red', 'Blue')),
    scouter_name    text not null default '',
    metrics         jsonb not null default '{}'::jsonb,
    updated_at_utc  timestamptz not null default now()
);

-- Indexes for fast event pulls, per-team analytics, and dynamic JSONB queries
create index if not exists idx_match_records_event_key
    on public.match_records (event_key);

create index if not exists idx_match_records_event_team
    on public.match_records (event_key, team_number);

create index if not exists idx_match_records_metrics_gin
    on public.match_records using gin (metrics);

-- Enable Row Level Security (RLS)
alter table public.match_records enable row level security;

-- Allow scouting clients using the project's Anon Key to upsert and pull event records.
-- NOTE: For stricter production security, scope policies to authenticated team accounts.
drop policy if exists "Allow anon read match_records" on public.match_records;
create policy "Allow anon read match_records"
    on public.match_records
    for select
    to anon, authenticated
    using (true);

drop policy if exists "Allow anon insert match_records" on public.match_records;
create policy "Allow anon insert match_records"
    on public.match_records
    for insert
    to anon, authenticated
    with check (true);

drop policy if exists "Allow anon update match_records" on public.match_records;
create policy "Allow anon update match_records"
    on public.match_records
    for update
    to anon, authenticated
    using (true)
    with check (true);
