#!/usr/bin/env bash
# Yerel geliştirme için PostgreSQL 16'yı Docker'da başlatır (appsettings.Development.json ile aynı kullanıcı/şifre).
# Veri "sds-pg-dev" biriminde kalır; silmek için: docker rm -f sds-pg-dev && docker volume rm sds-pg-dev
set -e
if docker ps -a --format '{{.Names}}' | grep -qx sds-pg-dev; then
  docker start sds-pg-dev >/dev/null
else
  docker run -d --name sds-pg-dev -p 5432:5432 \
    -e POSTGRES_USER=sds -e POSTGRES_PASSWORD=sds_gelistirme -e POSTGRES_DB=sds \
    -v sds-pg-dev:/var/lib/postgresql/data postgres:16-alpine >/dev/null
fi
echo "PostgreSQL hazır: localhost:5432 (veritabanı sds)"
