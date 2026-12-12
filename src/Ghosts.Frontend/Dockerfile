# Build context is the repo root, as for src/Dockerfile-api: Crucible's shared image workflow builds every image from there.

# Build stage
FROM node:22-alpine AS builder

WORKDIR /app

COPY src/Ghosts.Frontend/package*.json ./
RUN npm ci

COPY src/Ghosts.Frontend/ .
RUN npm run build -- --configuration production

# Production stage
FROM nginx:alpine

RUN rm -rf /usr/share/nginx/html/*
COPY src/Ghosts.Frontend/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=builder /app/dist/Ghosts.Frontend/browser /usr/share/nginx/html
# The commit this image is built from, as build.json beside index.html: the footer shows it as the UI's build
ARG COMMIT=""
RUN printf '{"commit":"%.7s"}\n' "$COMMIT" > /usr/share/nginx/html/build.json
COPY src/Ghosts.Frontend/docker-entrypoint.sh /docker-entrypoint.d/90-config.sh
# APP_BASEHREF (e.g. /ghosts): the root path the app is served under, set when the container starts
COPY src/Ghosts.Frontend/nginx-basehref.sh /docker-entrypoint.d/80-basehref.sh
RUN sed -i 's/\r$//' /docker-entrypoint.d/90-config.sh /docker-entrypoint.d/80-basehref.sh && \
    chmod +x /docker-entrypoint.d/90-config.sh /docker-entrypoint.d/80-basehref.sh

EXPOSE 80

ENTRYPOINT ["/docker-entrypoint.sh"]
CMD ["nginx", "-g", "daemon off;"]
