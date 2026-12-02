-- Only the SHA-256 of a key is stored: a database dump cannot be replayed as a credential.
CREATE TABLE router_kely.keys (
    id bigint PRIMARY KEY,
    user_id bigint NOT NULL REFERENCES router_kely.users (id) ON DELETE CASCADE,
    name text NOT NULL,
    sha256 text NOT NULL UNIQUE,
    display_prefix text NOT NULL,
    last_four text NOT NULL,
    enabled boolean NOT NULL
);
CREATE INDEX keys_user ON router_kely.keys (user_id);
