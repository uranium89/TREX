# syntax=docker/dockerfile:1.7

# Node 22 LTS slim. The pi-bridge is a Node service; Trex.Api itself stays pure .NET.
FROM node:22-slim AS build
WORKDIR /app
ENV npm_config_audit=false \
    npm_config_fund=false
COPY package.json package-lock.json ./
RUN npm ci
COPY tsconfig.json ./
COPY src ./src
RUN npm run build && npm prune --omit=dev

FROM node:22-slim AS runtime
ENV NODE_ENV=production \
    HOST=0.0.0.0 \
    PORT=8090 \
    PI_CODING_AGENT_DIR=/var/lib/pi-agent \
    PATH=/app/node_modules/.bin:$PATH
WORKDIR /app
COPY --from=build /app/package.json ./
COPY --from=build /app/node_modules ./node_modules
COPY --from=build /app/dist ./dist
RUN mkdir -p /var/lib/pi-agent && chown -R node:node /var/lib/pi-agent
USER node
EXPOSE 8090
HEALTHCHECK --interval=30s --timeout=5s --retries=3 \
    CMD node -e "fetch('http://127.0.0.1:8090/health').then(r=>process.exit(r.ok?0:1)).catch(()=>process.exit(1))"
CMD ["node", "dist/src/server.js"]
