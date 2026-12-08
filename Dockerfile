# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

ARG SERVICE_NAME
RUN case "$SERVICE_NAME" in \
    IdentityService|SupportService|ChatService|KnowledgeService|NotificationService|WorkerService) ;; \
    *) echo "SERVICE_NAME must identify an IntraNova service." >&2; exit 1 ;; \
    esac

COPY . .

RUN dotnet restore "src/${SERVICE_NAME}/${SERVICE_NAME}.csproj"

RUN dotnet publish "src/${SERVICE_NAME}/${SERVICE_NAME}.csproj" \
    --configuration Release \
    --no-restore \
    --output /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app

ARG SERVICE_NAME
ENV SERVICE_DLL="${SERVICE_NAME}.dll" \
    ASPNETCORE_URLS=http://0.0.0.0:80 \
    ASPNETCORE_HTTP_PORTS=80

COPY --from=build /app/publish/ ./
RUN test -f "$SERVICE_DLL"

EXPOSE 80
USER $APP_UID

ENTRYPOINT ["sh", "-c", "exec dotnet \"$SERVICE_DLL\""]
