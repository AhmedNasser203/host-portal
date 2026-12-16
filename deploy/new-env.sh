#!/bin/sh
# Writes .env for `docker compose` with a fresh random value for every secret. Keeps an existing .env.
set -eu
cd "$(dirname "$0")/.."
if [ -f .env ]; then echo ".env already exists; delete it first to make new secrets."; exit 1; fi
rand() { openssl rand -hex 24; }
sha256() { if command -v sha256sum >/dev/null; then printf %s "$1" | sha256sum | cut -d' ' -f1; else printf %s "$1" | shasum -a 256 | cut -d' ' -f1; fi; }
api_key=$(rand)
umask 077
cat > .env <<ENV
# Secrets for the local compose run. Never commit this file.
CERT_PASSWORD=$(rand)
POSTGRES_PASSWORD=$(rand)
HOST_PORTAL_CLIENT_SECRET=$(rand)
IDENTITY_SERVICE_SECRET=$(rand)
SYSTEM_A_SERVICE_SECRET=$(rand)
SYSTEM_B_SERVICE_SECRET=$(rand)
SYSTEM_C_SERVICE_SECRET=$(rand)
LEAVE_REQUESTS_SERVICE_SECRET=$(rand)
SYSTEM_B_SHARED_SECRET=$(rand)
SYSTEM_C_API_KEY=$api_key
SYSTEM_C_API_KEY_SHA256=$(sha256 "$api_key")
LDAP_ADMIN_PASSWORD=$(rand)
PARTNER_IDP_CLIENT_SECRET=$(rand)
ENV
echo "Wrote .env"
