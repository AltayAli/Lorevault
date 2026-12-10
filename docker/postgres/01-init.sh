#!/usr/bin/env bash
# Runs once, on first start of an empty data volume (docker-entrypoint-initdb.d).
# Creates one login per consumer, each owning only its own schema.
set -euo pipefail

psql -v ON_ERROR_STOP=1 \
  --username "$POSTGRES_USER" \
  --dbname "$POSTGRES_DB" \
  -v db="$POSTGRES_DB" \
  -v app_user="$APP_DB_USER" \
  -v app_password="$APP_DB_PASSWORD" \
  -v kc_user="$KEYCLOAK_DB_USER" \
  -v kc_password="$KEYCLOAK_DB_PASSWORD" <<'SQL'
-- Lock down defaults: nobody connects or creates in public unless granted.
REVOKE ALL ON DATABASE :"db" FROM PUBLIC;
REVOKE CREATE ON SCHEMA public FROM PUBLIC;

CREATE ROLE :"app_user" LOGIN PASSWORD :'app_password';
CREATE ROLE :"kc_user"  LOGIN PASSWORD :'kc_password';

GRANT CONNECT ON DATABASE :"db" TO :"app_user", :"kc_user";

CREATE SCHEMA app      AUTHORIZATION :"app_user";
CREATE SCHEMA hangfire AUTHORIZATION :"app_user";
CREATE SCHEMA keycloak AUTHORIZATION :"kc_user";

-- pgvector lives in public so its `vector` type is visible from any schema.
CREATE EXTENSION IF NOT EXISTS vector SCHEMA public;
GRANT USAGE ON SCHEMA public TO :"app_user";

ALTER ROLE :"app_user" SET search_path = app, public;
ALTER ROLE :"kc_user"  SET search_path = keycloak;
SQL
