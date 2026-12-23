# onalsitetakip.com web app. Build context: clients/ (docker-compose.site-management.production.yml).
FROM node:22.24.0-alpine AS build
WORKDIR /workspace/clients/site-management

COPY site-management/package.json site-management/package-lock.json ./
RUN npm ci --ignore-scripts

COPY site-management/ ./
# 18.12.2026: GA4 ids and consent helpers shared with the other web apps.
COPY shared/ /workspace/clients/shared/
# prebuild writes the design tokens (design/tokens.json -> src/styles/tokens.css).
RUN npm run build -- --configuration production

# Unprivileged nginx: runs as UID 101 and listens on 8080.
FROM nginxinc/nginx-unprivileged:1.27.5-alpine AS runtime
COPY site-management/deploy/nginx.conf /etc/nginx/conf.d/default.conf
COPY site-management/deploy/nginx-security-headers.conf /etc/nginx/snippets/security-headers.conf
COPY --from=build /workspace/clients/site-management/dist/site-management/browser /usr/share/nginx/html

EXPOSE 8080
HEALTHCHECK --interval=10s --timeout=5s --retries=6 \
  CMD wget --spider --no-verbose http://127.0.0.1:8080/health/live || exit 1
