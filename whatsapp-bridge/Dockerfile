FROM node:22-bookworm-slim

RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates chromium chromium-sandbox fonts-liberation gosu tini \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
ENV NODE_ENV=production \
    PUPPETEER_SKIP_DOWNLOAD=true \
    PUPPETEER_EXECUTABLE_PATH=/usr/bin/chromium \
    BRIDGE_HOST=:: \
    BRIDGE_DATA_DIR=/data
COPY package.json package-lock.json ./
RUN npm ci --omit=dev
COPY server.mjs entrypoint.sh ./
RUN sed -i 's/\r$//' entrypoint.sh

ENTRYPOINT ["tini", "--", "sh", "/app/entrypoint.sh"]
CMD ["node", "/app/server.mjs"]
