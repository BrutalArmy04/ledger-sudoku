#!/bin/sh
# -b stops with an error code, so a failed script also fails the job.
exec sqlcmd -S "$SQL_SERVER" -d "$SQL_DATABASE" -l 60 -b -i /app/bootstrap.sql \
  --authentication-method ActiveDirectoryManagedIdentity -U "$ADMIN_CLIENT_ID" \
  -v API_CLIENT_ID="$API_CLIENT_ID" FUNC_CLIENT_ID="$FUNC_CLIENT_ID" MIGRATE_CLIENT_ID="$MIGRATE_CLIENT_ID"
