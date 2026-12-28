# Only sqlcmd and the bootstrap script. Build context: infra/sql.
FROM alpine:3.25.1 AS sqlcmd
ADD --checksum=sha256:2e41111d2e00782d50b9f8887bf603890af1e85e308708703e4ce27dc3c410e7 \
    https://github.com/microsoft/go-sqlcmd/releases/download/v1.11.0/sqlcmd-linux-amd64.tar.bz2 /tmp/sqlcmd.tar.bz2
RUN tar -xjf /tmp/sqlcmd.tar.bz2 -C /usr/local/bin sqlcmd && chmod 755 /usr/local/bin/sqlcmd

FROM alpine:3.25.1
COPY --from=sqlcmd /usr/local/bin/sqlcmd /usr/local/bin/sqlcmd
COPY --chmod=644 bootstrap.sql /app/bootstrap.sql
COPY --chmod=755 run.sh /app/run.sh
USER 65532
ENTRYPOINT ["/app/run.sh"]
