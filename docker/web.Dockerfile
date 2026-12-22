FROM node:26-alpine AS build
WORKDIR /web
COPY src/FinoraBank.Web/package.json src/FinoraBank.Web/package-lock.json ./
RUN npm ci --no-fund --no-audit
COPY src/FinoraBank.Web/ ./
RUN npm run build

FROM nginxinc/nginx-unprivileged:stable-alpine
COPY docker/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /web/dist /usr/share/nginx/html
EXPOSE 8080
