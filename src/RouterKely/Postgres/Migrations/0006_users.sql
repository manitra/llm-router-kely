-- The environment administrator lives in the settings, not here, so it can never be edited away.
CREATE TABLE router_kely.users (
    id bigint PRIMARY KEY,
    name text NOT NULL,
    email text NOT NULL,
    role text NOT NULL CHECK (role IN ('user', 'admin')),
    enabled boolean NOT NULL,
    quota_nano_usd bigint CHECK (quota_nano_usd IS NULL OR quota_nano_usd >= 0)
);
CREATE UNIQUE INDEX users_email_unique ON router_kely.users (lower(email));
