# Bộ chạy dbt của đường ETL Data Lake → ClickHouse (task T4.1). Ghim phiên bản; không cài gì lúc chạy.
FROM python:3.12-slim
RUN pip install --no-cache-dir dbt-core==1.10.23 dbt-clickhouse==1.10.4 \
    && useradd --create-home --uid 10001 dbt \
    && mkdir /dbt && chown dbt:dbt /dbt
WORKDIR /dbt
COPY --chown=dbt:dbt . /dbt
USER dbt
ENV DBT_PROFILES_DIR=/dbt
ENTRYPOINT ["/bin/sh", "/dbt/chay-dinh-ky.sh"]
