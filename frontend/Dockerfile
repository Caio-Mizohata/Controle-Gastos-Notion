FROM node:26-slim AS build
WORKDIR /src
COPY package.json package-lock.json ./
# --ignore-scripts: evita baixar o Electron, que só o app desktop usa.
RUN npm ci --ignore-scripts --no-audit --no-fund
COPY . .
RUN npm run build

FROM nginx:stable-alpine
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /src/dist/frontend/browser /usr/share/nginx/html
EXPOSE 80
