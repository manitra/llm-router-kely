-- One row, bumped by every save. A replica that sees a lower number reloads, so a change written
-- by one pod reaches all of them without a rollout.
CREATE TABLE router_kely.version (
    id smallint PRIMARY KEY CHECK (id = 1),
    version bigint NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now()
);
INSERT INTO router_kely.version (id, version) VALUES (1, 1);
