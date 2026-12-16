# One Dockerfile for every app in the solution: compose (or your pipeline) picks the app with two build arguments.
#
#   docker build -f deploy/Dockerfile --build-arg PROJECT=src/Host/HostPortal.Host/HostPortal.Host.csproj \
#                --build-arg ASSEMBLY=HostPortal.Host -t host-portal/host .
#
# Behind a proxy that inspects TLS, pass its CA so npm and NuGet trust it:  --secret id=extra_ca,src=/path/to/ca.crt

# 1. Front ends: the shell (into the host's wwwroot) and the Leave requests module (into that system's wwwroot).
FROM node:22-alpine AS frontend
WORKDIR /src/src/Frontend
COPY src/Frontend/package.json src/Frontend/package-lock.json ./
COPY src/Frontend/apps/shell/package.json apps/shell/
COPY src/Frontend/apps/leave-requests/package.json apps/leave-requests/
COPY src/Frontend/packages/portal-sdk/package.json packages/portal-sdk/
RUN --mount=type=secret,id=extra_ca,required=false \
    if [ -f /run/secrets/extra_ca ]; then export NODE_EXTRA_CA_CERTS=/run/secrets/extra_ca; fi; \
    npm ci --no-audit --no-fund
COPY src/Frontend/ ./
RUN npm run build

# 2. The .NET app.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG PROJECT
ENV DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/ src/
COPY tools/ tools/
RUN --mount=type=secret,id=extra_ca,required=false \
    if [ -f /run/secrets/extra_ca ]; then cp /run/secrets/extra_ca /usr/local/share/ca-certificates/extra.crt && update-ca-certificates; fi; \
    dotnet restore "$PROJECT"
COPY --from=frontend /src/src/Host/HostPortal.Host/wwwroot src/Host/HostPortal.Host/wwwroot
COPY --from=frontend /src/src/Systems/LeaveRequests.Api/wwwroot src/Systems/LeaveRequests.Api/wwwroot
RUN dotnet publish "$PROJECT" -c Release --no-restore -o /app

# 3. Runtime: no SDK, runs as the image's non-root user.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
ARG ASSEMBLY
ENV DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
WORKDIR /app
COPY --from=build /app .
# A fixed name for the app's own launcher, so the entry point needs no shell: a shell would drop settings whose
# names contain "-" (such as Portal__Systems__system-a__Destination) from the environment.
# Writable places for volumes (keys, SQLite files) are owned by the app user, so a new volume inherits it.
RUN ln -s "/app/${ASSEMBLY}" /app/entrypoint && mkdir -p /keys /data && chown "$APP_UID" /keys /data
USER $APP_UID
ENTRYPOINT ["/app/entrypoint"]
