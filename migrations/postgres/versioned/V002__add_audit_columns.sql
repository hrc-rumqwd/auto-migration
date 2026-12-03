-- V002: Add audit columns to core tables
ALTER TABLE users
    ADD COLUMN IF NOT EXISTS updated_at_utc TIMESTAMPTZ NULL;

ALTER TABLE orders
    ADD COLUMN IF NOT EXISTS updated_at_utc TIMESTAMPTZ NULL,
    ADD COLUMN IF NOT EXISTS notes TEXT NULL;
