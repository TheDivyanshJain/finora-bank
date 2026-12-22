FROM node:26-alpine AS build
WORKDIR /web
COPY src/FinoraBank.Web/package.json src/FinoraBank.Web/package-lock.json ./
RUN npm ci --no-fund --no-audit
COPY src/FinoraBank.Web/ ./
RUN npm run build

FROM nginxinc/nginx-unprivileged:stable-alpine
# Security fixes released after the base image was built. The image runs as user 101 again afterwards.
USER root
RUN apk upgrade --no-cache
USER 101
COPY docker/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /web/dist /usr/share/nginx/html
EXPOSE 8080
