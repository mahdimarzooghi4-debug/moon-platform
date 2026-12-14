FROM public.ecr.aws/docker/library/node:22-alpine AS build
WORKDIR /app

# WebP encoder for the public hero build step.
RUN apk add --no-cache libwebp-tools

COPY package.json package-lock.json ./
RUN npm ci --no-audit --no-fund

COPY . .

ARG VITE_OIDC_AUTHORITY
ARG VITE_OIDC_CLIENT_ID=moon-web
ARG VITE_API_BASE_URL
ENV VITE_OIDC_AUTHORITY=${VITE_OIDC_AUTHORITY}
ENV VITE_OIDC_CLIENT_ID=${VITE_OIDC_CLIENT_ID}
ENV VITE_API_BASE_URL=${VITE_API_BASE_URL}
ARG NODE_OPTIONS=--max-old-space-size=5120
ENV NODE_OPTIONS=${NODE_OPTIONS}

RUN test -n "$VITE_OIDC_AUTHORITY" \
    && test -n "$VITE_OIDC_CLIENT_ID" \
    && test -n "$VITE_API_BASE_URL" \
    && npm run build

FROM ghcr.io/nginx/nginx-unprivileged:stable-alpine AS runtime
COPY deploy/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
## COPY writes image assets during build; final runtime stays unprivileged.
COPY --from=build /app/dist/assets/mah-hero/landing.webp /usr/share/nginx/html/assets/mah-hero/landing-0e973307.webp

EXPOSE 8080
