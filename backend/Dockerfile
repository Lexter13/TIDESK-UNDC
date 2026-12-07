# TIDESK backend (API + PostgreSQL). Contexto de build: la RAÍZ del repo (necesita database/).
# Dokploy: Dockerfile Path = backend/Dockerfile | Docker Context Path = . | puerto 5000
# Requiere DATABASE_URL=postgresql://usuario:clave@host:5432/base   (no necesita volumen)
FROM debian:12-slim

RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        mono-runtime mono-mcs libmono-system-web-extensions4.0-cil \
        ca-certificates ca-certificates-mono postgresql-client curl tzdata \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app

COPY backend/API/TideskLocalServer.cs /src/
RUN mcs -nologo -optimize+ -out:/app/TideskLocalServer.exe \
        -r:System.Web.Extensions.dll /src/TideskLocalServer.cs

# Esquema y datos iniciales (se importan solo si la base está vacía)
COPY database/ /app/database/

ENV TZ=America/Lima \
    LANG=C.UTF-8 \
    TIDESK_PORT=5000

EXPOSE 5000

# El backend espera hasta 90 s a que PostgreSQL responda
HEALTHCHECK --interval=20s --timeout=5s --start-period=120s --retries=3 \
  CMD curl -fs -o /dev/null "http://localhost:${TIDESK_PORT}/api/auth/google/config" || exit 1

CMD ["sh", "-c", ": \"${DATABASE_URL:?Falta la variable de entorno DATABASE_URL}\"; exec mono /app/TideskLocalServer.exe --port \"$TIDESK_PORT\""]
