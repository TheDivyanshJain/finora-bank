FROM node:26-alpine AS build
WORKDIR /web
COPY src/FinoraBank.Web/package.json src/FinoraBank.Web/package-lock.json ./
RUN npm ci --no-fund --no-audit
COPY src/FinoraBank.Web/ ./
RUN npm run build

# nginx from Alpine's own repository, which ships security fixes sooner than the prebuilt nginx images.
FROM alpine:3.24
# The upgrade brings in fixes released after the alpine image itself was built.
RUN apk upgrade --no-cache && apk add --no-cache nginx
COPY docker/nginx.main.conf /etc/nginx/nginx.conf
COPY docker/nginx.conf /etc/nginx/http.d/default.conf
COPY --from=build /web/dist /usr/share/nginx/html
USER 101
EXPOSE 8080
CMD ["nginx", "-e", "/dev/stderr", "-g", "daemon off;"]
