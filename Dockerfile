FROM mono:latest

RUN apt-get update && apt-get install -y --no-install-recommends \
    postgresql-client \
    ca-certificates \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY . .

ENV TZ=America/Lima
EXPOSE 5000

CMD ["mono", "backend/API/TideskLocalServer.exe"]
