-- bearlp 跨地点打印服务 · 初始库结构
-- 2026-11-16 · 评估基线 2026.11.16.4
-- 约定：
--   1) 作业在提交时固定 station_id、job_id、printer_key、template_code、template_sha256、字段与份数；
--      (station_id, idempotency_key) 唯一，保证同一个提交键只产生一条作业。
--   2) 作业授权与状态事件都在事务内完成；jobs 行是当前状态，job_events 只追加不修改。
--   3) 模板发布记录单独存放：站端上报的模板清单不等于已发布版本，只有管理员发布后才可路由。

create table if not exists stations (
    station_id          text        primary key,
    name                text        not null,
    site_id             text        not null,
    device_id           text        not null unique,
    device_secret_hash  text        not null,
    enabled             boolean     not null default true,
    engine_version      text,
    legacy_enabled      boolean     not null default false,
    last_seen_at        timestamptz,
    created_at          timestamptz not null default now()
);

create table if not exists station_queues (
    station_id      text        not null references stations(station_id) on delete cascade,
    printer_key     text        not null,
    printer_name    text        not null,
    available       boolean     not null default false,
    updated_at      timestamptz not null default now(),
    primary key (station_id, printer_key)
);

create table if not exists station_templates (
    station_id      text        not null references stations(station_id) on delete cascade,
    template_code   text        not null,
    template_sha256 char(64)    not null,
    fields          jsonb       not null,
    published_at    timestamptz not null default now(),
    published_by    text        not null,
    revoked_at      timestamptz,
    primary key (station_id, template_code)
);

create table if not exists jobs (
    station_id          text        not null references stations(station_id),
    job_id              text        not null,
    idempotency_key     text        not null,
    site_id             text        not null,
    printer_key         text        not null,
    template_code       text        not null,
    template_sha256     char(64)    not null,
    fields              jsonb       not null,
    copies              integer     not null check (copies between 1 and 32767),
    submitted_by        text        not null,
    created_at          timestamptz not null,
    expires_at          timestamptz not null,
    state               text        not null check (state in
                        ('pending','claimed','authorized','submitted','delivered','failed','uncertain','expired')),
    claim_token         text,
    claim_expires_at    timestamptz,
    permit_issued_at    timestamptz,
    queue_accepted_at   timestamptz,
    delivery_source     text,
    last_event_at       timestamptz not null,
    original_job_id     text,
    reprint_reason      text,
    updated_at          timestamptz not null default now(),
    primary key (station_id, job_id),
    unique (station_id, idempotency_key),
    foreign key (station_id, original_job_id) references jobs(station_id, job_id)
);

create index if not exists jobs_pending_idx on jobs (station_id, created_at)
    where state in ('pending','claimed');
create index if not exists jobs_site_idx on jobs (site_id, created_at desc);

create table if not exists job_events (
    event_id    bigserial   primary key,
    station_id  text        not null,
    job_id      text        not null,
    type        text        not null,
    source      text        not null,
    actor       text        not null,
    detail      text,
    at          timestamptz not null default now(),
    foreign key (station_id, job_id) references jobs(station_id, job_id) on delete cascade
);

create index if not exists job_events_job_idx on job_events (station_id, job_id, event_id);

create table if not exists preview_requests (
    preview_id      text        primary key,
    station_id      text        not null references stations(station_id) on delete cascade,
    printer_key     text        not null,
    template_code   text        not null,
    fields          jsonb       not null,
    copies          integer     not null check (copies between 1 and 32767),
    state           text        not null check (state in ('pending','ready','expired')),
    template_sha256 char(64),
    png             bytea,
    created_at      timestamptz not null default now(),
    expires_at      timestamptz not null,
    completed_at    timestamptz
);

create index if not exists preview_pending_idx on preview_requests (station_id, created_at)
    where state = 'pending';

