-- Epoch Time-Travel Debugging: Initial Schema
-- Run against PostgreSQL 14+

CREATE TABLE IF NOT EXISTS state_change_events (
    id                  UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    entity_type         VARCHAR(200) NOT NULL,
    entity_id           VARCHAR(200) NOT NULL,
    change_type         VARCHAR(20) NOT NULL,
    previous_state      JSONB,
    current_state       JSONB NOT NULL,
    changed_properties  JSONB DEFAULT '[]',
    occurred_at         TIMESTAMPTZ NOT NULL,
    correlation_id      VARCHAR(200),
    causation_id        VARCHAR(200),
    user_id             VARCHAR(200),
    request_id          VARCHAR(200)
);

CREATE INDEX IF NOT EXISTS idx_state_entity
    ON state_change_events(entity_type, entity_id, occurred_at DESC);
CREATE INDEX IF NOT EXISTS idx_state_correlation
    ON state_change_events(correlation_id);
CREATE INDEX IF NOT EXISTS idx_state_request
    ON state_change_events(request_id);

CREATE TABLE IF NOT EXISTS request_traces (
    id              UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    request_id      VARCHAR(200) NOT NULL UNIQUE,
    http_method     VARCHAR(10) NOT NULL,
    path            VARCHAR(2000) NOT NULL,
    request_body    TEXT,
    status_code     INT NOT NULL,
    response_body   TEXT,
    duration_ms     INT NOT NULL,
    user_id         VARCHAR(200),
    headers         JSONB DEFAULT '{}',
    occurred_at     TIMESTAMPTZ NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_traces_occurred
    ON request_traces(occurred_at DESC);
CREATE INDEX IF NOT EXISTS idx_traces_path
    ON request_traces(path, occurred_at DESC);

-- Retention cleanup function
CREATE OR REPLACE FUNCTION epoch_cleanup(retention_days INT DEFAULT 90)
RETURNS VOID AS $$
BEGIN
    DELETE FROM state_change_events
    WHERE occurred_at < NOW() - (retention_days || ' days')::INTERVAL;

    DELETE FROM request_traces
    WHERE occurred_at < NOW() - (retention_days || ' days')::INTERVAL;
END;
$$ LANGUAGE plpgsql;
