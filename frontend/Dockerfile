# TIDESK frontend (nginx). Contexto de build: la carpeta frontend/.
# Dokploy: Dockerfile Path = frontend/Dockerfile | Docker Context Path = frontend | puerto 80
# API_UPSTREAM = host:puerto interno del backend
FROM nginx:1.27-alpine

COPY dist/index.html /usr/share/nginx/html/index.html
COPY nginx.conf.template /etc/nginx/templates/default.conf.template

ENV TZ=America/Lima \
    API_UPSTREAM=tidesk-backend:5000 \
    NGINX_ENVSUBST_FILTER=^API_UPSTREAM$

EXPOSE 80

HEALTHCHECK --interval=20s --timeout=5s --retries=3 \
  CMD wget -qO /dev/null http://127.0.0.1/nginx-health || exit 1
