# Build stage
FROM node:22-alpine AS builder

WORKDIR /app

COPY package*.json ./
RUN npm ci

COPY . .
RUN npm run build -- --configuration production

# Production stage
FROM nginx:alpine

RUN rm -rf /usr/share/nginx/html/*
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=builder /app/dist/Ghosts.Frontend/browser /usr/share/nginx/html
COPY docker-entrypoint.sh /docker-entrypoint.d/90-config.sh
# APP_BASEHREF (e.g. /ghosts): the root path the app is served under, set when the container starts
COPY nginx-basehref.sh /docker-entrypoint.d/80-basehref.sh
RUN sed -i 's/\r$//' /docker-entrypoint.d/90-config.sh /docker-entrypoint.d/80-basehref.sh && \
    chmod +x /docker-entrypoint.d/90-config.sh /docker-entrypoint.d/80-basehref.sh

EXPOSE 80

ENTRYPOINT ["/docker-entrypoint.sh"]
CMD ["nginx", "-g", "daemon off;"]
