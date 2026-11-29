#!/usr/bin/env bash
# One-time move of Master Hızlı Okuma's and maxkoç's newsletter addresses and Master Hızlı Okuma's contact messages
# into the shared contact form and newsletter of the four sites (site-service, schema "site"; 28.11.2026).
#
#   infrastructure/scripts/site-forms-import.sh            dry run: counts only, nothing is written to the site database
#   infrastructure/scripts/site-forms-import.sh --apply    copies in one transaction; running it again adds nothing twice
#
# What moves and how:
#   - Master Hızlı Okuma subscribers (speed_reading.cms_newsletter_subscribers, not deleted):
#       Active -> Confirmed, Unsubscribed -> Unsubscribed, PendingConfirmation (link still valid) -> Pending.
#       LegacyUnconfirmed rows never gave the double opt-in; they are not moved (counted only).
#       The privacy and consent versions, consent and confirmation times and the link digests come along, so old
#       confirmation and leaving links keep working.
#   - maxkoç subscribers (coaching.cms_newsletter_subscribers) the same way, with every old way out
#     (coaching.cms_newsletter_unsubscribe_tokens).
#   - Master Hızlı Okuma contact messages (speed_reading.cms_contact_messages, not deleted): the subject goes in front
#     of the message; an answer sent from the old screen comes along as the answer.
#   - Master Hızlı Okuma's contact details (e-mail, phone, address, working hours from the old "ContactPage" content
#     blocks) become that site's own contact details (site.contact_details, 29.11.2026) unless the site already has them.
#     The old map was an embedded map address; it is not moved (the panel takes a map link instead).
# An address already on the shared list of the same site is left as it is. Nothing in the old databases changes.
# Only counts are printed: no address, name or message.
set -euo pipefail

APPLY=false
[[ "${1:-}" == "--apply" ]] && APPLY=true
CONTAINER="${POSTGRES_CONTAINER:-postgres}"
SITE_DB="${SITE_DB:-eduivme_site}"
HO_DB="${HO_DB:-speedreading_owned_db}"
COACHING_DB="${COACHING_DB:-coaching_db}"

psql_in() { docker exec -i "$CONTAINER" sh -c "psql -X -q -v ON_ERROR_STOP=1 -At -U \"\$POSTGRES_USER\" -d '$1'"; }
# The query goes in on standard input, so its quoted column names need no shell escaping.
copy_out() { printf '%s\n' "\\copy ($2) to stdout with (format csv)" | docker exec -i "$CONTAINER" sh -c "psql -X -q -v ON_ERROR_STOP=1 -U \"\$POSTGRES_USER\" -d '$1'"; }
copy_in() { docker exec -i "$CONTAINER" sh -c "psql -X -q -v ON_ERROR_STOP=1 -U \"\$POSTGRES_USER\" -d '$SITE_DB' -c \"\\copy $1 from stdin with (format csv)\""; }

echo "site-forms-import: $([[ $APPLY == true ]] && echo APPLY || echo 'DRY RUN')"

# The shared tables must exist (site-service migrations 20261128170000_SharedSiteForms and 20261129080000_AddSiteContactDetails).
[[ "$(echo "select count(*) from information_schema.tables where table_schema='site' and table_name in ('subscriber_tokens','campaigns','contact_details');" | psql_in "$SITE_DB")" == "3" ]] \
  || { echo "STOP: the site database does not have the shared forms tables yet (run site-migrations first)."; exit 1; }

psql_in "$SITE_DB" <<'SQL'
set client_min_messages to warning;
drop table if exists site.import_ho_subscribers, site.import_ho_messages, site.import_koc_subscribers, site.import_koc_tokens, site.import_ho_contact;
create table site.import_ho_contact (key text, value text);
create table site.import_ho_subscribers (id uuid, email text, status text, privacy_version int, consent_statement text, consented_at timestamptz,
  confirmed_at timestamptz, unsubscribed_at timestamptz, confirmation_hash text, confirmation_expires timestamptz, confirmation_sent timestamptz,
  unsubscribe_hash text, source text, created_at timestamptz);
create table site.import_ho_messages (id uuid, name text, email text, subject text, message text, is_replied boolean, replied_at timestamptz,
  replied_by uuid, reply text, created_at timestamptz, updated_at timestamptz);
create table site.import_koc_subscribers (id uuid, email text, status text, consent_text text, consented_at timestamptz, confirmed_at timestamptz,
  unsubscribed_at timestamptz, confirmation_hash text, confirmation_expires timestamptz, unsubscribe_hash text, source text, created_at timestamptz);
create table site.import_koc_tokens (subscriber_id uuid, token_hash text, created_at timestamptz);
SQL

copy_out "$HO_DB" 'select id, lower("Email"), "Status", "PrivacyPolicyVersion", "ConsentStatementVersion", "ConsentedAt", "ConfirmedAt", "UnsubscribedAt", "ConfirmationTokenHash", "ConfirmationTokenExpiresAt", "ConfirmationSentAt", "UnsubscribeTokenHash", "Source", "CreatedAt" from speed_reading.cms_newsletter_subscribers where not "IsDeleted"' \
  | copy_in site.import_ho_subscribers
copy_out "$HO_DB" 'select id, "Name", lower("Email"), "Subject", "Message", "IsReplied", "RepliedAt", "RepliedBy", "ReplyContent", "CreatedAt", "UpdatedAt" from speed_reading.cms_contact_messages where not "IsDeleted"' \
  | copy_in site.import_ho_messages
HO_CONTACT_QUERY="select \"Key\", \"Value\" from speed_reading.cms_content_blocks where \"Group\" = 'ContactPage' and not \"IsDeleted\" and \"Key\" in ('contact_email', 'contact_phone', 'contact_address', 'contact_working_hours') and coalesce(trim(\"Value\"), '') <> ''"
copy_out "$HO_DB" "$HO_CONTACT_QUERY" \
  | copy_in site.import_ho_contact
copy_out "$COACHING_DB" 'select "Id", lower("Email"), "Status", "ConsentTextVersion", "ConsentedAt", "ConfirmedAt", "UnsubscribedAt", "ConfirmationTokenHash", "ConfirmationTokenExpiresAt", "UnsubscribeTokenHash", "Source", "CreatedAt" from coaching.cms_newsletter_subscribers' \
  | copy_in site.import_koc_subscribers
copy_out "$COACHING_DB" 'select "SubscriberId", "TokenHash", "CreatedAt" from coaching.cms_newsletter_unsubscribe_tokens' \
  | copy_in site.import_koc_tokens

echo "-- read from the old databases (rows by status)"
psql_in "$SITE_DB" <<'SQL'
select 'hizli-okuma abone ' || coalesce(status, '-') || ': ' || count(*) from site.import_ho_subscribers group by status order by status;
select 'maxkoc abone ' || coalesce(status, '-') || ': ' || count(*) from site.import_koc_subscribers group by status order by status;
select 'hizli-okuma mesaj: ' || count(*) || ' (yanitlanmis ' || count(*) filter (where is_replied) || ')' from site.import_ho_messages;
select 'maxkoc eski cikis baglantisi: ' || count(*) from site.import_koc_tokens;
select 'hizli-okuma iletisim bilgisi (dolu alan): ' || count(distinct key) from site.import_ho_contact;
SQL

# The rows that would move: status mapped, a pending link only while it is still valid, nothing already on the list.
psql_in "$SITE_DB" <<'SQL'
create or replace view site.import_plan as
select 'masterhizliokuma'::text as site, s.id, s.email,
  case s.status when 'Active' then 2 when 'Unsubscribed' then 3 else 1 end as status,
  s.privacy_version, nullif(substring(s.consent_statement from '-v([0-9]+)$'), '')::int as consent_version,
  s.consented_at, s.confirmed_at, s.unsubscribed_at,
  case when s.status = 'PendingConfirmation' then s.confirmation_hash end as confirmation_hash, s.confirmation_expires, s.confirmation_sent,
  s.unsubscribe_hash, left(coalesce(nullif(s.source, ''), 'hizli-okuma'), 40) as source, s.created_at
from site.import_ho_subscribers s
where (s.status in ('Active', 'Unsubscribed') or (s.status = 'PendingConfirmation' and s.confirmation_expires > now()))
  and not exists (select 1 from site.subscribers x where x."Site" = 'masterhizliokuma' and x."Email" = s.email)
union all
select 'maxkoc', s.id, s.email,
  case s.status when 'Active' then 2 when 'Unsubscribed' then 3 else 1 end,
  nullif(substring(s.consent_text from 'privacy-v([0-9]+)'), '')::int, nullif(substring(s.consent_text from 'newsletter-consent-v([0-9]+)'), '')::int,
  s.consented_at, s.confirmed_at, s.unsubscribed_at,
  case when s.status = 'PendingConfirmation' then s.confirmation_hash end, s.confirmation_expires, s.consented_at,
  s.unsubscribe_hash, left(coalesce(nullif(s.source, ''), 'maxkoc'), 40), s.created_at
from site.import_koc_subscribers s
where (s.status in ('Active', 'Unsubscribed') or (s.status = 'PendingConfirmation' and s.confirmation_expires > now()))
  and not exists (select 1 from site.subscribers x where x."Site" = 'maxkoc' and x."Email" = s.email);
SQL

echo "-- would move"
psql_in "$SITE_DB" <<'SQL'
select site || ' abone ' || case status when 1 then 'Pending' when 2 then 'Confirmed' else 'Unsubscribed' end || ': ' || count(*) from site.import_plan group by site, status order by site, status;
select 'hizli-okuma LegacyUnconfirmed (tasinmaz): ' || count(*) from site.import_ho_subscribers where status = 'LegacyUnconfirmed';
select 'suresi dolmus onay bekleyen (tasinmaz): ' || (select count(*) from site.import_ho_subscribers where status = 'PendingConfirmation' and not coalesce(confirmation_expires > now(), false))
  + (select count(*) from site.import_koc_subscribers where status = 'PendingConfirmation' and not coalesce(confirmation_expires > now(), false));
select 'zaten listede olan adres (dokunulmaz): ' || ((select count(*) from site.import_ho_subscribers s join site.subscribers x on x."Site" = 'masterhizliokuma' and x."Email" = s.email)
  + (select count(*) from site.import_koc_subscribers s join site.subscribers x on x."Site" = 'maxkoc' and x."Email" = s.email));
select 'hizli-okuma mesaj (yeni): ' || count(*) from site.import_ho_messages m where not exists (select 1 from site.contact_messages x where x."Id" = m.id);
select 'hizli-okuma iletisim bilgisi: ' || case
  when exists (select 1 from site.contact_details where "Key" = 'masterhizliokuma') then 'sitede zaten var (dokunulmaz)'
  when exists (select 1 from site.import_ho_contact) then 'tasinacak'
  else 'tasinacak bilgi yok' end;
SQL

if [[ $APPLY == true ]]; then
  psql_in "$SITE_DB" <<'SQL'
begin;
-- The plan is fixed first: once the addresses are in, the view would no longer list them.
create temporary table plan_rows on commit drop as select * from site.import_plan;
insert into site.subscribers ("Id", "Site", "Email", "Status", "Source", "CreatedAt", "ConfirmedAt", "UnsubscribedAt", "ConfirmationTokenHash",
  "ConfirmationExpiresAt", "ConfirmationSentAt", "PrivacyVersion", "ConsentVersion", "ConsentedAt")
select p.id, p.site, p.email, p.status, p.source, p.created_at, p.confirmed_at, p.unsubscribed_at, p.confirmation_hash,
  case when p.confirmation_hash is not null then p.confirmation_expires end, p.confirmation_sent, p.privacy_version, p.consent_version, p.consented_at
from plan_rows p
on conflict do nothing;

-- Every old way out of a moved address keeps working.
insert into site.subscriber_tokens ("Id", "SubscriberId", "TokenHash", "CreatedAt")
select gen_random_uuid(), t.subscriber_id, t.token_hash, coalesce(t.created_at, now())
from (
  select p.id as subscriber_id, p.unsubscribe_hash as token_hash, p.created_at from plan_rows p where p.unsubscribe_hash is not null
  union
  select k.subscriber_id, k.token_hash, k.created_at from site.import_koc_tokens k join plan_rows p on p.site = 'maxkoc' and p.id = k.subscriber_id
) t
where exists (select 1 from site.subscribers s where s."Id" = t.subscriber_id)
on conflict do nothing;

insert into site.contact_messages ("Id", "Site", "Name", "Organization", "Email", "Phone", "Message", "ConsentAt", "CreatedAt", "AnsweredAt",
  "AnsweredByUserId", "Reply", "RepliedAt", "RepliedByUserId")
select m.id, 'masterhizliokuma', left(coalesce(nullif(m.name, ''), '-'), 120), null, left(m.email, 320), null,
  left(case when coalesce(m.subject, '') <> '' then 'Konu: ' || m.subject || E'\n\n' else '' end || m.message, 4000),
  m.created_at, m.created_at,
  case when m.is_replied then coalesce(m.replied_at, m.updated_at, m.created_at) end, case when m.is_replied then m.replied_by end,
  left(m.reply, 4000), m.replied_at, m.replied_by
from site.import_ho_messages m
on conflict do nothing;

-- Master Hızlı Okuma's own contact details, only when there is something to move and the site has none yet.
insert into site.contact_details ("Key", "Email", "Phone", "Address", "WorkingHours", "MapUrl", "HideEmail", "HidePhone", "HideAddress",
  "HideWorkingHours", "HideMapUrl", "UpdatedAt", "UpdatedByUserId")
select 'masterhizliokuma',
  left(lower(trim(max(value) filter (where key = 'contact_email'))), 254),
  left(trim(max(value) filter (where key = 'contact_phone')), 40),
  left(trim(max(value) filter (where key = 'contact_address')), 300),
  left(trim(max(value) filter (where key = 'contact_working_hours')), 200),
  null, false, false, false, false, false, now(), '00000000-0000-0000-0000-000000000000'
from site.import_ho_contact
having count(*) > 0
on conflict do nothing;
commit;
SQL
  echo "-- applied; now on the shared list"
  psql_in "$SITE_DB" <<'SQL'
select "Site" || ' abone ' || case "Status" when 1 then 'Pending' when 2 then 'Confirmed' else 'Unsubscribed' end || ': ' || count(*) from site.subscribers
  where "Site" in ('masterhizliokuma', 'maxkoc') group by "Site", "Status" order by "Site", "Status";
select 'cikis baglantisi (masterhizliokuma + maxkoc): ' || count(*) from site.subscriber_tokens t join site.subscribers s on s."Id" = t."SubscriberId" where s."Site" in ('masterhizliokuma', 'maxkoc');
select 'masterhizliokuma mesaj: ' || count(*) from site.contact_messages where "Site" = 'masterhizliokuma';
select 'masterhizliokuma iletisim bilgisi: ' || count(*) from site.contact_details where "Key" = 'masterhizliokuma';
SQL
fi

psql_in "$SITE_DB" <<'SQL'
set client_min_messages to warning;
drop view if exists site.import_plan;
set client_min_messages to warning;
drop table if exists site.import_ho_subscribers, site.import_ho_messages, site.import_koc_subscribers, site.import_koc_tokens, site.import_ho_contact;
SQL
echo "site-forms-import: done"
